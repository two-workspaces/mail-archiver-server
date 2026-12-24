// Runs before Mail-Archiver: checks the variables and waits for Postgres. It ends with 0 when
// Mail-Archiver can start. Anything that would stop the app from starting is shown on a page
// instead, and the deploy stays up, so that it doesn't restart in a loop.
using System.Collections;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;

const string Data = "/data";
const string KeyName = "Security__CredentialEncryptionKey";
const string DatabaseName = "ConnectionStrings__DefaultConnection";

static string Env(string name) => (Environment.GetEnvironmentVariable(name) ?? "").Trim();
static string Code(string text) => $"<code>{WebUtility.HtmlEncode(text)}</code>";

var page = new Notice(int.Parse(Env("PORT")));

if (args is ["memory", var megabytes])
	await page.Stay("Mail-Archiver needs more memory",
		$"This service may use {WebUtility.HtmlEncode(megabytes)} MB, and Mail-Archiver needs at least 1 GB: with less, exports are cut short and large messages fail to open. " +
		"Railway's Free plan stops at 0.5 GB per service. On a larger plan, raise the limit under the service's Settings, Resource limits, and redeploy. " +
		$"({Code("MEMORY_CHECK=false")} skips this check.)");

if (Env("RAILWAY_ENVIRONMENT") != "" && Env("VOLUME_CHECK") != "false"
	&& !File.ReadLines("/proc/self/mounts").Any(line => line.Split(' ')[1] == Data))
	await page.Stay($"Attach a volume at {Data}",
		$"Mail-Archiver keeps the keys of its sign-ins in {Code(Data)}, and this service has no volume there. Right-click the service on the Railway canvas, choose <b>Attach volume</b>, " +
		$"set the mount path to {Code(Data)} and redeploy. ({Code("VOLUME_CHECK=false")} skips this check.)");

// ---- the administrator
var admin = Env("Authentication__Username");
if (admin == "" || admin.Length > 50 || admin.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
	await page.Stay("Fix Authentication__Username", "The service variable <b>Authentication__Username</b> is the name you sign in with: 1 to 50 characters without spaces, such as <code>admin</code>. Set it and redeploy.");
var password = Env("Authentication__Password");
// The passwords in Mail-Archiver's own documentation and examples.
string[] known = ["secure123!", "TempPass123!", "TempEmergencyPass2026!", "YourNewSecurePassword", "YourNewSecurePassword2026!"];
if (password.Length < 12 || known.Contains(password))
	await page.Stay("Set Authentication__Password",
		"The service variable <b>Authentication__Password</b> is the password of the first sign-in. It is empty, shorter than 12 characters or printed in Mail-Archiver's documentation. The template generates one; set a long random one and redeploy.");
if (Env("Authentication__Enabled").Equals("false", StringComparison.OrdinalIgnoreCase))
	await page.Stay("Remove Authentication__Enabled", "Mail-Archiver doesn't start without sign-in. Remove the service variable <b>Authentication__Enabled</b> and redeploy.");

// ---- the key that encrypts the stored mailbox passwords
static byte[]? Key(string text)
{
	try { var key = Convert.FromBase64String(text); return key.Length == 32 ? key : null; }
	catch (FormatException) { return null; }
}
var key = Key(Env(KeyName));
if (key is null)
	await page.Stay($"Fix {KeyName}",
		$"The service variable <b>{KeyName}</b> encrypts the mailbox passwords in the database, and Mail-Archiver would store them readable without it. It must be 32 random bytes in base64 (44 characters). " +
		$"If this archive already has mailboxes, put its old key back; a new one can use the output of {Code("openssl rand -base64 32")}. Set it and redeploy.");
static string Fingerprint(byte[] bytes) => Convert.ToHexString(SHA256.HashData([.. "mail-archiver:"u8, .. bytes]))[..32];
var fingerprintFile = $"{Data}/.railway-key-fingerprint";
if (File.Exists(fingerprintFile))
{
	var stored = File.ReadAllText(fingerprintFile).Trim();
	var previous = Key(Env($"{KeyName}Previous"));
	if (stored != "" && stored != Fingerprint(key!) && (previous is null || stored != Fingerprint(previous)))
		await page.Stay($"{KeyName} has changed",
			$"The service variable <b>{KeyName}</b> is not the key this archive was set up with, so the passwords of your mailboxes can't be read. Put the old key back and redeploy. " +
			$"To move to a new key, set the old one as {Code($"{KeyName}Previous")} as well. If the old key is lost, delete {Code(fingerprintFile)} on the volume, redeploy and enter each mailbox password again.");
}

// ---- everything else Mail-Archiver reads as a number or a switch: one that can't be read stops it
using (var settings = JsonDocument.Parse(File.ReadAllText("/app/appsettings.json"), new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }))
	foreach (var (name, value) in Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
		.Select(e => ((string)e.Key, ((string?)e.Value ?? "").Trim())).Where(e => e.Item1.Contains("__")).OrderBy(e => e.Item1))
	{
		var node = settings.RootElement;
		var found = true;
		foreach (var part in name.Split("__"))
		{
			var next = node.ValueKind == JsonValueKind.Object
				? node.EnumerateObject().Where(p => p.Name.Equals(part, StringComparison.OrdinalIgnoreCase)).Select(p => (JsonElement?)p.Value).FirstOrDefault()
				: null;
			if (next is null) { found = false; break; }
			node = next.Value;
		}
		if (!found) continue;
		var wanted = node.ValueKind switch
		{
			JsonValueKind.Number when !int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) || n < 0
				=> $"a whole number, such as {Code(node.GetRawText())}",
			JsonValueKind.True or JsonValueKind.False when !bool.TryParse(value, out _) => "<code>true</code> or <code>false</code>",
			_ => null,
		};
		if (value == "0" && name.ToLowerInvariant() is ("mailsync__intervalminutes" or "batchoperation__batchsize")) wanted = "a whole number from 1";
		if (name.Equals("MailSync__FullSyncIntervalHours", StringComparison.OrdinalIgnoreCase) && value != "" && !(int.TryParse(value, out var hours) && hours > 0))
			wanted = "a whole number of hours, or removed";
		if (name.Equals("TimeZone__DisplayTimeZoneId", StringComparison.OrdinalIgnoreCase) && !TimeZoneInfo.TryFindSystemTimeZoneById(value, out _))
			wanted = "a time zone name such as <code>Europe/Berlin</code> or <code>Etc/UTC</code>";
		if (wanted is not null)
			await page.Stay($"Fix {name}", $"The service variable <b>{WebUtility.HtmlEncode(name)}</b> ({Code(value)}) must be {wanted}. Correct it, or remove the variable to use the default, and redeploy.");
	}

// ---- Postgres
NpgsqlConnectionStringBuilder? database = null;
try { database = new(Env(DatabaseName)) { Timeout = 8, CommandTimeout = 15, Pooling = false }; }
catch (Exception e) when (e is ArgumentException or FormatException) { }
if (string.IsNullOrEmpty(database?.Host) || string.IsNullOrEmpty(database.Username) || string.IsNullOrEmpty(database.Database) || string.IsNullOrEmpty(database.Password))
	await page.Stay($"Fix {DatabaseName}",
		$"The service variable <b>{DatabaseName}</b> must name the database as {Code("Host=…;Port=5432;Database=…;Username=…;Password=…")}. The template fills it in from its Postgres service with ${{{{Postgres.…}}}} references; put those back and redeploy.");

var started = DateTime.UtcNow;
for (var attempt = 1; ; attempt++)
{
	string problem;
	try
	{
		await using var db = new NpgsqlConnection(database!.ConnectionString);
		await db.OpenAsync();
		await using var command = new NpgsqlCommand("SELECT current_setting('server_version')", db);
		Notice.Log($"Postgres {await command.ExecuteScalarAsync()} is ready");
		break;
	}
	catch (PostgresException e) when (e.SqlState is "28P01" or "28000" or "3D000" or "42501")
	{
		problem = e.MessageText;
		page.Show("The database refused the sign-in",
			$"Postgres at {Code(database!.Host!)} answered: {Code(problem)}. Check <b>{DatabaseName}</b> against the variables of the Postgres service, then redeploy. " +
			"Postgres keeps the password it was first started with: changing <code>POSTGRES_PASSWORD</code> later doesn't change it.", ready: true);
	}
	catch (Exception e)
	{
		problem = e.InnerException?.Message ?? e.Message;
		var waited = DateTime.UtcNow - started;
		// After five minutes this is no longer a slow start: the deploy counts as up, with this page.
		if (waited > TimeSpan.FromSeconds(10))
			page.Show("Waiting for Postgres",
				$"Mail-Archiver is waiting for Postgres at {Code(database!.Host!)} ({Code(problem)}). On a first deploy this takes a minute; if it lasts, check that the Postgres service is running. Mail-Archiver starts by itself once it answers.",
				ready: waited > TimeSpan.FromMinutes(5));
	}
	if (attempt == 1 || attempt % 20 == 0) Notice.Log($"waiting for Postgres: {problem}");
	await Task.Delay(TimeSpan.FromSeconds(attempt < 60 ? 3 : 15));
}

File.WriteAllText(fingerprintFile, Fingerprint(key!) + "\n");
await page.Close();

// One page for every address, reloading itself.
class Notice(int port)
{
	WebApplication? _server;
	string _html = "", _title = "";
	bool _ready;

	public static void Log(string text) => Console.WriteLine($"railway: {text}");

	public void Show(string title, string body, bool ready)
	{
		if (title != _title) Log($"{title}. {WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(body, "<[^>]+>", ""))}");
		(_title, _ready) = (title, ready);
		_html = $$$"""
			<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
			<meta http-equiv="refresh" content="20"><title>{{{title}}}</title>
			<style>body{font:16px/1.6 system-ui,sans-serif;max-width:42rem;margin:12vh auto;padding:0 1.25rem;color:#1f2933;background:#f7f8fa}
			h1{font-size:1.5rem;line-height:1.3}code{background:#e6e9ee;padding:.1em .3em;border-radius:4px;overflow-wrap:anywhere}small{color:#52606d}
			@media(prefers-color-scheme:dark){body{color:#e4e7eb;background:#15191e}code{background:#2a313a}small{color:#9aa5b1}}</style></head>
			<body><h1>{{{title}}}</h1><p>{{{body}}}</p><p><small>Variables are in the service's Variables tab on Railway. This page reloads itself.</small></p></body></html>
			""";
		if (_server is not null) return;
		var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = "/opt/railway" });
		builder.Logging.ClearProviders();
		builder.WebHost.ConfigureKestrel(o => o.ListenAnyIP(port));
		_server = builder.Build();
		_server.Run(async context =>
		{
			context.Response.StatusCode = _ready ? 200 : 503;
			context.Response.ContentType = "text/html; charset=utf-8";
			context.Response.Headers.CacheControl = "no-store";
			await context.Response.WriteAsync(_html);
		});
		_server.Start();
	}

	// Until a variable changes, which redeploys the service.
	public async Task Stay(string title, string body)
	{
		Show(title, body, ready: true);
		await _server!.WaitForShutdownAsync();
		Environment.Exit(0);
	}

	public async Task Close()
	{
		if (_server is not null) await _server.StopAsync(TimeSpan.FromSeconds(2));
	}
}
