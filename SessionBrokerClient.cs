using System.Net.Http;
using System.Net.Http.Json;
using System.Net;
using System.Net.WebSockets;

namespace ToprakConnect;

internal sealed class SessionBrokerClient : IDisposable
{
    private readonly HttpClient _httpClient;

    public SessionBrokerClient(string serverUrl)
    {
        var normalizedUrl = serverUrl.EndsWith("/", StringComparison.Ordinal)
            ? serverUrl
            : serverUrl + "/";
        _httpClient = new HttpClient { BaseAddress = new Uri(normalizedUrl) };
    }

    public async Task<HostInvite> CreateHostAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsync("api/hosts", content: null, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<HostInvite>(cancellationToken)
            ?? throw new InvalidOperationException("The server returned an empty host invitation.");
    }

    public async Task<JoinRequest> RequestJoinAsync(string hostId, string joinCode, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync(
            $"api/hosts/{Uri.EscapeDataString(hostId)}/requests",
            new { joinCode },
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new UnauthorizedAccessException("The invitation code is incorrect or has already been used.");
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new KeyNotFoundException("The invitation was not found or has expired.");
        if (response.StatusCode == HttpStatusCode.Conflict)
            throw new InvalidOperationException("The invitation code has already been used.");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JoinRequest>(cancellationToken)
            ?? throw new InvalidOperationException("The server returned an empty join request.");
    }

    public async Task<IReadOnlyList<PendingJoinRequest>> GetPendingRequestsAsync(
        HostInvite host,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"api/hosts/{Uri.EscapeDataString(host.Id)}/requests");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", host.HostToken);
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<PendingJoinRequest>>(cancellationToken)
            ?? [];
    }

    public async Task DecideAsync(
        HostInvite host,
        string requestId,
        bool approve,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/hosts/{Uri.EscapeDataString(host.Id)}/requests/{Uri.EscapeDataString(requestId)}/decision")
        {
            Content = JsonContent.Create(new { approve })
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", host.HostToken);
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task<string> GetRequestStatusAsync(
        JoinRequest request,
        CancellationToken cancellationToken = default)
    {
        using var message = new HttpRequestMessage(
            HttpMethod.Get,
            $"api/requests/{Uri.EscapeDataString(request.RequestId)}");
        message.Headers.Add("X-Request-Token", request.RequestToken);
        using var response = await _httpClient.SendAsync(message, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<RequestStatus>(cancellationToken)
            ?? throw new InvalidOperationException("The server returned an empty request status.");
        return result.Status;
    }

    public async Task<ClientWebSocket> ConnectRelayAsync(string requestId, string token, bool isHost, CancellationToken cancellationToken = default)
    {
        var baseUri = _httpClient.BaseAddress!;
        var builder = new UriBuilder(baseUri)
        {
            Scheme = baseUri.Scheme == Uri.UriSchemeHttps ? "wss" : "ws",
            Path = $"ws/{(isHost ? "host" : "join")}/{Uri.EscapeDataString(requestId)}",
            Query = string.Empty
        };
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader(isHost ? "Authorization" : "X-Request-Token", isHost ? $"Bearer {token}" : token);
        try
        {
            await socket.ConnectAsync(builder.Uri, cancellationToken);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public void Dispose() => _httpClient.Dispose();
}

internal sealed record HostInvite(string Id, string JoinCode, string HostToken, DateTimeOffset ExpiresAt);
internal sealed record JoinRequest(string RequestId, string RequestToken, DateTimeOffset ExpiresAt);
internal sealed record PendingJoinRequest(string RequestId, DateTimeOffset CreatedAt);
internal sealed record RequestStatus(string Status);
