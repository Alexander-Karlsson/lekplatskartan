using System.Net;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Lekplatskartan.E2E.Host;

internal static class BrowserTestHost
{
    // The test host runs the actual API with a loopback consent page and simulated Google backchannel.
    public static async Task Main(string[] args)
    {
        if (args is not [var webRoot] || !Path.IsPathFullyQualified(webRoot) ||
            !File.Exists(Path.Combine(webRoot, "index.html")) ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ConnectionStrings__Default")))
        {
            throw new InvalidOperationException("Set the E2E connection string and pass the absolute path to the built SPA.");
        }

        await using var factory = new WebApplicationFactory<Program>();
        await using var app = factory.WithWebHostBuilder(builder => builder.UseEnvironment("E2E")
            .UseContentRoot(Path.Combine(Directory.GetCurrentDirectory(), "src", "Lekplatskartan.Api"))
            .UseWebRoot(webRoot)
            .UseUrls("http://localhost:5081")
            // Only the API on port 5080 processes photos, so a second worker with a different storage root can never reject an upload.
            .UseSetting("Photos:RunJobs", "false")
            .UseSetting("Auth:AllowHttp", "true")
            .UseSetting("Authentication:Google:ClientId", "browser-test-client")
            .UseSetting("Authentication:Google:ClientSecret", "browser-test-placeholder")
            .ConfigureTestServices(services =>
            {
                services.Configure<GoogleOptions>("Google", options =>
                {
                    options.AuthorizationEndpoint = "http://127.0.0.1:5081/test-google-consent";
                    options.Backchannel = new HttpClient(new GoogleBackchannel());
                });
                services.AddSingleton<IStartupFilter, GoogleConsent>();
            }));
        app.UseKestrel();
        app.StartServer();
        var stopping = app.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        await Task.Delay(Timeout.InfiniteTimeSpan, stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private sealed class GoogleConsent : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Map("/test-google-consent", provider => provider.Run(async ctx =>
            {
                const string callback = "http://localhost:5081/signin-google";
                var query = ctx.Request.Query;
                if (query["redirect_uri"] != callback || string.IsNullOrEmpty(query["state"]) ||
                    string.IsNullOrEmpty(query["code_challenge"]) ||
                    !Guid.TryParse(ctx.Request.Cookies["test-google-subject"], out var subject))
                {
                    ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }
                var url = QueryHelpers.AddQueryString(callback, new Dictionary<string, string?>
                {
                    ["state"] = query["state"].ToString(),
                    ["code"] = subject.ToString()
                });
                ctx.Response.ContentType = "text/html";
                await ctx.Response.WriteAsync($"""<a href="{HtmlEncoder.Default.Encode(url)}">Authorize test account</a>""");
            }));
            next(app);
        };
    }

    private sealed class GoogleBackchannel : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            switch (request.RequestUri?.AbsoluteUri)
            {
                case "https://oauth2.googleapis.com/token":
                    var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                    if (Guid.TryParse(QueryHelpers.ParseQuery(body)["code"], out var code))
                    {
                        return Ok(new { access_token = code.ToString(), token_type = "Bearer" });
                    }
                    break;
                case "https://www.googleapis.com/oauth2/v3/userinfo":
                    if (Guid.TryParse(request.Headers.Authorization?.Parameter, out var subject))
                    {
                        return Ok(new { sub = subject.ToString(), email = $"google-browser-{subject}@example.test", email_verified = true });
                    }
                    break;
            }
            throw new InvalidOperationException("Unexpected Google backchannel request.");
        }

        private static HttpResponseMessage Ok<T>(T body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }
}
