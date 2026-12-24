using Windows.Networking.Connectivity;

namespace SimpleMALClient.Services;

/// <summary>
/// Keeps track of whether MyAnimeList can be reached, by watching how the app's own requests to it go
/// (it never sends any itself) and whether Windows has a network connection at all.
/// </summary>
public sealed partial class ConnectionMonitor
{
    public bool IsReachable { get; private set; } = true;

    /// <summary>Raised when IsReachable changes. Can come from any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised when Windows' network connection changes and there is one again. Can come from any thread.</summary>
    public event EventHandler? NetworkBack;

    public ConnectionMonitor()
    {
        NetworkInformation.NetworkStatusChanged += _ =>
        {
            if (!HasNetwork) Report(false);
            else if (!IsReachable) NetworkBack?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>False with Wi-Fi off, the cable unplugged, etc. True doesn't promise that the internet works.</summary>
    public static bool HasNetwork
    {
        get
        {
            try
            {
                return NetworkInformation.GetInternetConnectionProfile() is not null;
            }
            catch (Exception)
            {
                return true; // Windows couldn't say
            }
        }
    }

    public void Report(bool reachable)
    {
        if (IsReachable == reachable) return;
        IsReachable = reachable;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>True if the request never got an answer (as opposed to the server answering with an error).</summary>
    public static bool IsConnectionFailure(Exception e) =>
        e is HttpRequestException { StatusCode: null } or TaskCanceledException { InnerException: TimeoutException };

    /// <summary>Sits inside the HttpClient used for MyAnimeList and reports how each request went.</summary>
    public sealed partial class Handler(ConnectionMonitor monitor) : DelegatingHandler(new HttpClientHandler())
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            try
            {
                var response = await base.SendAsync(request, ct).ConfigureAwait(false);
                monitor.Report(true); // any answer will do, even an error
                return response;
            }
            catch (HttpRequestException)
            {
                monitor.Report(false);
                throw;
            }
        }
    }
}
