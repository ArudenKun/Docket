using System.Text.Json;
using PocketBase.SDK;
using PocketBase.SDK.Abstractions;

namespace Docket.Core.Tests.Support;

public sealed class CapturedRequest
{
    public required string Method { get; init; }
    public required string Path { get; init; }
    public required IReadOnlyDictionary<string, object?> Query { get; init; }
    public required IReadOnlyDictionary<string, string> Headers { get; init; }
    public object? Body { get; init; }
    public JsonElement BatchPayload { get; init; }

    public string? QueryValue(string key) =>
        Query.TryGetValue(key, out var value) ? Convert.ToString(value) : null;

    public Dictionary<string, object?> BodyAsDictionary() =>
        Body as Dictionary<string, object?>
        ?? throw new InvalidOperationException(
            $"Request body is not a dictionary: {Body?.GetType().Name ?? "null"}"
        );

    public IReadOnlyList<JsonElement> BatchRequests() =>
        BatchPayload.ValueKind == JsonValueKind.Object
        && BatchPayload.TryGetProperty("requests", out var requests)
            ? requests.EnumerateArray().Select(item => item.Clone()).ToArray()
            : [];
}

public sealed class FakePocketBaseTransport : IPocketBaseTransport
{
    private readonly Lock _gate = new();
    private readonly List<CapturedRequest> _requests = [];

    public IAuthStore AuthStore { get; set; } = new AuthStore();

    public JsonSerializerOptions JsonSerializerOptions { get; } =
        new() { PropertyNameCaseInsensitive = true };

    public Func<CapturedRequest, JsonElement> Handler { get; set; } =
        request =>
            throw new InvalidOperationException(
                $"No handler configured for {request.Method} {request.Path}."
            );

    public IReadOnlyList<CapturedRequest> Requests
    {
        get
        {
            lock (_gate)
                return _requests.ToArray();
        }
    }

    public IReadOnlyList<CapturedRequest> RequestsTo(string path) =>
        Requests.Where(request => request.Path == path).ToArray();

    public string BuildUrl(string path) =>
        string.IsNullOrEmpty(path) ? "http://localhost" : "http://localhost/" + path.TrimStart('/');

    public async Task<JsonElement> SendAsync(
        string path,
        SendOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        var request = await CaptureAsync(path, options, cancellationToken).ConfigureAwait(false);

        lock (_gate)
            _requests.Add(request);

        return Handler(request);
    }

    public async Task<T?> SendAsync<T>(
        string path,
        SendOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        var request = await CaptureAsync(path, options, cancellationToken).ConfigureAwait(false);

        lock (_gate)
            _requests.Add(request);

        var response = Handler(request);

        if (typeof(T) == typeof(JsonElement))
            return (T)(object)response;

        if (response.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return default;

        return response.Deserialize<T>(JsonSerializerOptions);
    }

    public static JsonElement Json(object? value) => JsonSerializer.SerializeToElement(value);

    public static JsonElement List(
        IEnumerable<object> items,
        int page = 1,
        int perPage = 200,
        int? totalItems = null,
        int? totalPages = null
    )
    {
        var itemList = items.ToList();
        return Json(
            new
            {
                page,
                perPage,
                totalItems = totalItems ?? itemList.Count,
                totalPages = totalPages ?? 1,
                items = itemList,
            }
        );
    }

    public static JsonElement EmptyList(int page = 1, int perPage = 200) => List([], page, perPage);

    public static JsonElement BatchResponse() => Json(Array.Empty<object>());

    private static async Task<CapturedRequest> CaptureAsync(
        string path,
        SendOptions? options,
        CancellationToken cancellationToken
    )
    {
        options ??= new SendOptions();

        var body = options.Body;
        JsonElement batchPayload = default;

        if (body is MultipartFormDataContent multipart)
        {
            foreach (var part in multipart)
            {
                var disposition = part.Headers.ContentDisposition;
                var name = disposition?.Name?.Trim('"');
                if (name is "@jsonPayload" or "requests")
                {
                    var json = await part.ReadAsStringAsync(cancellationToken)
                        .ConfigureAwait(false);
                    using var document = JsonDocument.Parse(json);
                    batchPayload = document.RootElement.Clone();
                    break;
                }
            }

            multipart.Dispose();
            body = null;
        }

        return new CapturedRequest
        {
            Method = options.Method.Method,
            Path = path,
            Query = new Dictionary<string, object?>(options.Query),
            Headers = new Dictionary<string, string>(
                options.Headers,
                StringComparer.OrdinalIgnoreCase
            ),
            Body = body,
            BatchPayload = batchPayload,
        };
    }
}
