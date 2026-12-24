// Loaded into Mail-Archiver itself (DOTNET_STARTUP_HOOKS and ASPNETCORE_HOSTINGSTARTUPASSEMBLIES
// in railway-entrypoint.sh and the Dockerfile). Changes nothing in the app's own code.
using System.Net;
using System.Text.RegularExpressions;
using Npgsql;

[assembly: HostingStartup(typeof(RailwayFront))]

// .NET runs this before the app's Main. The app's list of assemblies doesn't know this file, so
// hand it over when ASP.NET Core asks for it by name.
internal class StartupHook
{
	public static void Initialize() =>
		System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (_, name) =>
			name.Name == "Railway" ? typeof(RailwayFront).Assembly : null;
}

public class RailwayFront : IHostingStartup, IStartupFilter
{
	static readonly SemaphoreSlim Gate = new(1, 1);
	static DateTime _checked;
	static bool _healthy;

	// Showing, exporting or restoring a message, and sending an attachment, each keep the whole
	// message in memory, several times over while it is put together. Only so many at once; the
	// others wait their turn. railway-entrypoint.sh sets the number from the memory limit.
	static readonly SemaphoreSlim Messages = new(
		int.TryParse(Environment.GetEnvironmentVariable("MESSAGES_AT_ONCE"), out var n) && n > 0 ? n : 2);
	static readonly Regex OneMessage = new(
		@"^/(Emails/(Details|RawContent|Attachment\w*|DownloadAllAttachments|Export|Restore)(/|$)|InvoicePreview/|api/v1/emails/\d+)",
		RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	public void Configure(IWebHostBuilder builder) =>
		builder.ConfigureServices(services => services.Insert(0, ServiceDescriptor.Singleton<IStartupFilter>(this)));

	public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
	{
		var connection = app.ApplicationServices.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection");
		app.Use(async (context, following) =>
		{
			var request = context.Request;
			if (request.Path == "/healthz")
			{
				var ok = await Healthy(connection);
				context.Response.StatusCode = ok ? 200 : 503;
				await context.Response.WriteAsync(ok ? "ok\n" : "the database isn't ready\n");
				return;
			}

			// Mail-Archiver allows five sign-in attempts in ten minutes per address, and takes the
			// last entry of X-Forwarded-For, which on Railway is Railway's own: one stranger would
			// lock everybody out. X-Real-IP is set by Railway's edge, which replaces one sent by
			// the visitor.
			var visitor = request.Headers["X-Real-IP"].ToString();
			request.Headers.Remove("X-Forwarded-For");
			request.Headers.Remove("X-Forwarded-Host");
			if (IPAddress.TryParse(visitor, out var address))
				request.Headers["X-Forwarded-For"] = address.ToString();

			if (!OneMessage.IsMatch(request.Path.Value ?? ""))
			{
				await following();
				return;
			}
			if (!await Messages.WaitAsync(TimeSpan.FromSeconds(60), context.RequestAborted))
			{
				context.Response.StatusCode = 503;
				context.Response.Headers.RetryAfter = "10";
				await context.Response.WriteAsync("Mail-Archiver is busy with other messages. Try again in a moment.\n");
				return;
			}
			try { await following(); }
			finally { Messages.Release(); }
		});
		next(app);
	};

	// Mail-Archiver logs a failed migration and starts anyway, so look for the first user it creates.
	static async Task<bool> Healthy(string? connection)
	{
		await Gate.WaitAsync();
		try
		{
			if (DateTime.UtcNow - _checked < TimeSpan.FromSeconds(3)) return _healthy;
			try
			{
				await using var db = new NpgsqlConnection(connection);
				await db.OpenAsync();
				await using var command = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM mail_archiver.\"Users\")", db) { CommandTimeout = 5 };
				_healthy = await command.ExecuteScalarAsync() is true;
			}
			catch (Exception)
			{
				_healthy = false;
			}
			_checked = DateTime.UtcNow;
			return _healthy;
		}
		finally
		{
			Gate.Release();
		}
	}
}
