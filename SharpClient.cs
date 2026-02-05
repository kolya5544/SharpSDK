using System.Net;
using System.Net.Http.Json;

namespace SharpSDK
{
	public sealed record Tokens(string AccessToken, string RefreshToken);

	public sealed class SharpClient
	{
		private static readonly Uri DefaultBaseUri = new("http://localhost:5173");
		private static readonly HttpMethod PatchMethod = new("PATCH");

		private readonly HttpClient _http;
		private Tokens? _tokens;
		private Task<bool>? _refreshInFlight;

		public SharpClient(HttpClient http, Uri baseUri)
		{
			_http = http ?? throw new ArgumentNullException(nameof(http));
			_http.BaseAddress = baseUri ?? throw new ArgumentNullException(nameof(baseUri));
		}

		public SharpClient(HttpClient http) : this(http, DefaultBaseUri)
		{
		}

		public Tokens? CurrentTokens => _tokens;

		public void SetTokens(Tokens? tokens) => _tokens = tokens;

		public async Task LoginAsync(string email, string password, CancellationToken cancellationToken = default)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(email);
			ArgumentException.ThrowIfNullOrWhiteSpace(password);

			var req = new LoginRequest(email, password);
			var res = await PostAsync<AuthResponse>("/v1/auth/login", req, cancellationToken).ConfigureAwait(false);
			_tokens = new Tokens(res.AccessToken, res.RefreshToken ?? string.Empty);
		}

		public async Task RegisterAsync(RegisterRequest req, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(req);
			var res = await PostAsync<AuthResponse>("/v1/auth/register", req, cancellationToken).ConfigureAwait(false);
			_tokens = new Tokens(res.AccessToken, res.RefreshToken ?? string.Empty);
		}

		public void Logout() => _tokens = null;

		public Task<T> GetAsync<T>(string path, CancellationToken cancellationToken = default) =>
			SendAsync<T>(HttpMethod.Get, path, null, cancellationToken);

		public Task<T> PostAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default) =>
			SendAsync<T>(HttpMethod.Post, path, body, cancellationToken);

		public Task<T> PutAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default) =>
			SendAsync<T>(HttpMethod.Put, path, body, cancellationToken);

		public Task<T> DeleteAsync<T>(string path, CancellationToken cancellationToken = default) =>
			SendAsync<T>(HttpMethod.Delete, path, null, cancellationToken);

		public Task<T> PatchAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default) =>
			SendAsync<T>(PatchMethod, path, body, cancellationToken);

		public async Task<bool> RefreshAsync(CancellationToken cancellationToken = default)
		{
			var refreshToken = _tokens?.RefreshToken;
			if (string.IsNullOrWhiteSpace(refreshToken))
				return false;

			try
			{
				var res = await SendAsync<AuthResponse>(HttpMethod.Post, "/v1/auth/refresh", new RefreshRequest(refreshToken), cancellationToken, retryOn401: false)
					.ConfigureAwait(false);

				_tokens = new Tokens(res.AccessToken, res.RefreshToken ?? refreshToken);
				return true;
			}
			catch
			{
				return false;
			}
		}

		private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken, bool retryOn401 = true)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(path);

			using var msg = new HttpRequestMessage(method, path);
			msg.Headers.Accept.ParseAdd("application/json");

			if (!string.IsNullOrWhiteSpace(_tokens?.AccessToken))
				msg.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _tokens!.AccessToken);

			if (body is not null)
				msg.Content = JsonContent.Create(body);

			using var res = await _http.SendAsync(msg, cancellationToken).ConfigureAwait(false);

			if (res.StatusCode == HttpStatusCode.Unauthorized && retryOn401)
			{
				var refreshOk = await SingleFlightRefresh(cancellationToken).ConfigureAwait(false);
				if (refreshOk)
					return await SendAsync<T>(method, path, body, cancellationToken, retryOn401: false).ConfigureAwait(false);
			}

			if (res.StatusCode == HttpStatusCode.NoContent)
				return default!;

			if (!res.IsSuccessStatusCode)
			{
				var text = await res.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				throw new HttpRequestException($"HTTP {(int)res.StatusCode} {res.ReasonPhrase}{(string.IsNullOrWhiteSpace(text) ? "" : $" — {text}")}");
			}

			var payload = await res.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken).ConfigureAwait(false);
			return payload ?? throw new InvalidOperationException("Response body was empty.");
		}

		private async Task<bool> SingleFlightRefresh(CancellationToken cancellationToken)
		{
			Task<bool> task;
			lock (this)
			{
				_refreshInFlight ??= RefreshAsync(cancellationToken);
				task = _refreshInFlight;
			}

			try
			{
				return await task.ConfigureAwait(false);
			}
			finally
			{
				lock (this)
				{
					if (ReferenceEquals(_refreshInFlight, task))
						_refreshInFlight = null;
				}
			}
		}
	}

	public sealed record RegisterRequest(string FullName, string Country, string Email, string Password);
	public sealed record LoginRequest(string Email, string Password);
	public sealed record AuthResponse(string AccessToken, string? RefreshToken);
	public sealed record RefreshRequest(string RefreshToken);
}
