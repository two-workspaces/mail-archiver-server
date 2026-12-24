#!/bin/bash
# Railway entrypoint for Mail-Archiver: sizes .NET to the memory the service has, checks the
# variables and waits for Postgres (railway/Program.cs), then runs Mail-Archiver and starts it
# again if it dies.
set -uo pipefail
log() { echo "railway: $*"; }

case "${PORT:-}" in
'' | *[!0-9]*) export PORT=5000 ;;
esac
export ASPNETCORE_URLS="http://+:$PORT"
unset ASPNETCORE_HTTP_PORTS

# On Railway, memory.max is the plan's limit. Some machines don't have the file and start with
# only part of their memory, so there the limit is a guess from MemTotal, and nothing is refused.
total=$(awk '$1 == "MemTotal:" { print int($2 / 1024) }' /proc/meminfo)
max=$(cat /sys/fs/cgroup/memory.max 2>/dev/null || echo unknown)
case "$max" in
*[!0-9]*)
	if [ "$total" -lt 900 ]; then limit=1000; elif [ "$total" -lt 1800 ]; then limit=2000; else limit=$total; fi
	log "memory: memory.max is $max, MemTotal ${total} MB; assuming ${limit} MB"
	;;
*)
	limit=$((max / 1048576))
	log "memory: the limit is ${limit} MB"
	if [ "$limit" -lt 900 ] && [ "${MEMORY_CHECK:-true}" != false ]; then
		exec dotnet /opt/railway/Railway.dll memory "$limit"
	fi
	;;
esac

# The heap stops short of the limit, so that one oversized message fails with an error in the
# app instead of getting the whole service killed. The rest is for .NET itself and its buffers.
if [ -z "${DOTNET_GCHeapHardLimit:-}${DOTNET_GCHeapHardLimitPercent:-}" ]; then
	heap=$((limit * 70 / 100))
	[ "$heap" -gt 4096 ] && heap=4096
	DOTNET_GCHeapHardLimit=$(printf '0x%x' $((heap * 1048576)))
	export DOTNET_GCHeapHardLimit
	log "memory: up to ${heap} MB for Mail-Archiver's heap"
fi

# Account exports load this many messages at a time, attachments included; upstream's 50 can be
# more than a gigabyte. A sync pauses after each batch, so smaller batches get shorter pauses.
# MESSAGES_AT_ONCE is for people opening mails: see railway/Front.cs.
between() { local n=$1; [ "$n" -lt "$2" ] && n=$2; [ "$n" -gt "$3" ] && n=$3; echo "$n"; }
: "${BatchOperation__BatchSize:=$(between $((limit / 190)) 5 50)}"
: "${BatchOperation__PauseBetweenBatchesMs:=$(between $((limit / 48)) 20 200)}"
: "${MESSAGES_AT_ONCE:=$(between $((limit / 400)) 1 16)}"
export BatchOperation__BatchSize BatchOperation__PauseBetweenBatchesMs MESSAGES_AT_ONCE

# The volume arrives owned by root; the app runs as its image's own unprivileged user.
mkdir -p /data/data-protection-keys /data/raw-messages
find /data ! -user app ! -path '*/lost+found*' -exec chown -h app:app {} +
chmod 700 /data/data-protection-keys

child=
stopping=
trap 'stopping=1; [ -n "$child" ] && kill -TERM "$child" 2>/dev/null' TERM INT
run() { # as the app's user, in the background so that SIGTERM gets through at once
	setpriv --reuid=app --regid=app --clear-groups env HOME=/tmp "$@" &
	child=$!
	while :; do
		wait "$child"
		code=$?
		kill -0 "$child" 2>/dev/null || break
	done
	child=
	[ -n "$stopping" ] && exit 0
	return "$code"
}

run env -u DOTNET_GCHeapHardLimit dotnet /opt/railway/Railway.dll || { log "the checks failed (code $?)"; exit 1; }

export DOTNET_STARTUP_HOOKS=/opt/railway/Railway.dll
# At its normal level Mail-Archiver writes the subject, sender and recipients of every archived
# message to the logs. These two parts only log problems here.
quiet=(env
	Logging__LogLevel__MailArchiver.Services.Core.EmailCoreService=Warning
	Logging__LogLevel__MailArchiver.Services.Providers.Graph.GraphMailArchiver=Warning)
while :; do
	run "${quiet[@]}" dotnet MailArchiver.dll "$@"
	code=$?
	case "$code" in
	137) log "Mail-Archiver was killed (code 137): almost always out of memory. Raise the service's memory limit. Starting it again; a sync continues where it stopped" ;;
	*) log "Mail-Archiver stopped (code $code); starting it again in 5 seconds" ;;
	esac
	sleep 5 &
	child=$!
	wait "$child"
	child=
	[ -n "$stopping" ] && exit 0
done
