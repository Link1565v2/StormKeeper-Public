using System.Net;
using PlexBackupApp;

// The page's sign-in: the code, the wait after wrong tries, and the gate every request goes through.
static partial class Tests
{
    static void SignInTests()
    {
        Console.WriteLine("Signing in");
        IPAddress A(string a) => IPAddress.Parse(a);
        Check("addresses counted together: one IPv6 network, or one IPv4 address", SignIn.Group(A("2001:db8:1:2:aaaa::1")).Equals(SignIn.Group(A("2001:db8:1:2:bbbb::9"))) && !SignIn.Group(A("2001:db8:1:2::1")).Equals(SignIn.Group(A("2001:db8:1:3::1")))
            && SignIn.Group(A("::ffff:10.1.1.1")).Equals(A("10.1.1.1")) && !SignIn.Group(A("::ffff:10.1.1.1")).Equals(SignIn.Group(A("::ffff:10.1.1.2"))));
        var door = new SignIn(false);
        string Try(string from, string code) => door.First(A(from), code, null, out _);
        for (int i = 1; i <= 5; i++) Try($"2001:db8:1:2::{i}", "WRONG");
        Check("five wrong tries from one network: it waits, even with the right code", Try("2001:db8:1:2::77", door.Code)?.StartsWith("Too many") == true);
        Check("...and nobody else does", Try("2001:db8:1:3::1", door.Code) == null && Try("::ffff:10.1.1.1", door.Code.ToLowerInvariant().Replace("-", "")) == null);

        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        door = new SignIn(false);
        var app = Web.Make(port, door, "app");
        app.MapGet("/api/secret", () => "secret"); app.MapPost("/api/secret", () => "done");
        app.StartAsync().Wait();
        try
        {
            using var http = new HttpClient(new HttpClientHandler { UseCookies = true }) { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
            int Ask(string how, string path, bool ours, string body = "{}")
            {
                var m = new HttpRequestMessage(new HttpMethod(how), path);
                if (how != "GET") m.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
                if (ours) m.Headers.Add("X-StormKeeper", "1");
                using var r = http.Send(m); return (int)r.StatusCode;
            }
            Check("not signed in: nothing but the door", Ask("GET", "/api/secret", false) == 401 && Ask("POST", "/api/secret", true) == 401 && Ask("GET", "/api/door", false) == 200);
            Check("the code lets one in", Ask("POST", "/api/first", true, $"{{\"code\":\"{door.Code}\"}}") == 200 && Ask("GET", "/api/secret", false) == 200);
            Check("signed in, but not asked by the page itself: refused", Ask("POST", "/api/secret", false) == 403 && Ask("POST", "/api/secret", true) == 200);
            Check("signed out again", Ask("POST", "/api/leave", true) == 200 && Ask("GET", "/api/secret", false) == 401);
        }
        finally { app.StopAsync().Wait(); }
    }
}
