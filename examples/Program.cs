using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SharpSDK;

static string Pick(string? a, string? b, string fallback) =>
	!string.IsNullOrWhiteSpace(a) ? a :
	!string.IsNullOrWhiteSpace(b) ? b :
	fallback;

var config = new ConfigurationBuilder()
	.AddUserSecrets<Program>(optional: true)
	.Build();

var email = Pick(
	config["SHARPSDK_EMAIL"],
	Environment.GetEnvironmentVariable("SHARPSDK_EMAIL"),
	"user@example.com");

var password = Pick(
	config["SHARPSDK_PASSWORD"],
	Environment.GetEnvironmentVariable("SHARPSDK_PASSWORD"),
	"password");

using var http = new HttpClient();
var client = new SharpClient(http); // defaults to http://localhost:5173

Console.WriteLine("Logging in...");
await client.LoginAsync(email, password);
Console.WriteLine("Logged in. AccessToken length: " + (client.CurrentTokens?.AccessToken?.Length ?? 0));

Console.WriteLine("GET /v1/dashboard/wallet");
var wallet = await client.GetAsync<JsonElement>("/v1/dashboard/wallet");
Console.WriteLine(wallet.ToString());

Console.WriteLine("POST /v1/orders (example)");
var placeOrderBody = new
{
	symbol = "BTCUSDT",
	side = "buy",
	type = "limit",
	qty = "0.1",
	price = "90000",
};

var order = await client.PostAsync<JsonElement>("/v1/orders", placeOrderBody);
Console.WriteLine(order.ToString());

if (order.ValueKind == JsonValueKind.Object && order.TryGetProperty("orderId", out var orderId))
{
	Console.WriteLine("orderId: " + orderId.GetString());
}
