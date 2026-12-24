# Mail-Archiver from its official image, pinned, with a thin start script for Railway.
# Bump the tag to upgrade; the database migrates itself at the next start.
FROM s1t5/mailarchiver:2612.1 AS app

# The checks, the notice page and the small front in front of the app (railway/).
# upgrade: skip
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
COPY --from=app /app/Npgsql.dll /ref/
COPY railway/ /src/
RUN dotnet publish /src/Railway.csproj -c Release -o /out

FROM app
COPY --from=build /out/ /opt/railway/
COPY --chmod=0755 railway-entrypoint.sh /usr/local/bin/

# Upstream's own user for this (UID 1654) exists in the image but isn't used by it. The folders
# below only hold files while a job runs: uploads being imported and exports being downloaded.
RUN set -eux; \
	mkdir -p /app/uploads /app/exports /app/imports; \
	chown app:app /app/uploads /app/exports /app/imports; \
	test -f /app/MailArchiver.dll

#   KeyPath, BasePath  what has to outlive a redeploy goes to the volume
#   CookieSameSite     "Strict" would sign people out on every link from another site
#   SmtpIngest         the release after 2612.1 brings a listener for incoming mail; it stays off,
#                      as Railway has no port 25 for it
#   gcServer=0         upstream asks for .NET's server heaps, one per CPU core, which on
#                      Railway's hosts takes several times the memory
#   HOSTINGSTARTUP...  loads /opt/railway/Railway.dll into the app: visitor addresses and /healthz
ENV DataProtection__KeyPath=/data/data-protection-keys \
	RawMessages__FileSystem__BasePath=/data/raw-messages \
	Authentication__CookieSameSite=Lax \
	SmtpIngest__Enabled=false \
	DOTNET_gcServer=0 \
	DOTNET_GCConserveMemory=5 \
	DOTNET_TieredPGO=0 \
	MALLOC_ARENA_MAX=2 \
	ASPNETCORE_HOSTINGSTARTUPASSEMBLIES=Railway

ENTRYPOINT ["railway-entrypoint.sh"]
CMD []
