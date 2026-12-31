using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace StreamerPro4.Core.Diagnostics;

public enum SendOutcome
{
    Sent,
    /// <summary>Sin internet o el servidor no contestó (después del reintento).</summary>
    NoConnection,
    /// <summary>Se acabó el tiempo (después del reintento).</summary>
    Timeout,
    /// <summary>429: ya se mandaron varios desde esta conexión.</summary>
    TooMany,
    /// <summary>413: demasiado grande.</summary>
    TooBig,
    /// <summary>Otro error del servidor (4xx/5xx) o respuesta rara.</summary>
    ServerError,
    /// <summary>La URL de la configuración no sirve.</summary>
    BadUrl,
    Cancelled,
}

/// <param name="Code">El código con que lo guardó el servidor (casi siempre el mismo que mandamos).</param>
public sealed record SendResult(SendOutcome Outcome, string? Code = null, int? Status = null, string? Detail = null)
{
    public bool Ok => Outcome == SendOutcome.Sent;
}

/// <summary>
/// Manda el informe (gzip) por HTTPS: un intento con límite de tiempo y UN reintento si falló la red, se acabó el
/// tiempo o el servidor dio 5xx/408. Nunca en el hilo de la interfaz (el llamador lo espera con await) y nada corre
/// si no se pide.
/// </summary>
public static class ReportSender
{
    public static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    public static bool IsUsableUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));

    public static async Task<SendResult> SendAsync(string? url, byte[] gzipJson, string code, string userAgent,
        HttpMessageHandler? handler = null, TimeSpan? attemptTimeout = null, TimeSpan? retryDelay = null, CancellationToken ct = default)
    {
        if (!IsUsableUrl(url)) return new SendResult(SendOutcome.BadUrl);
        // Sin seguir redirecciones: un 307/308 reenviaría el informe a otro servidor que la persona no escogió.
        using var http = handler == null
            ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }, disposeHandler: true)
            : new HttpClient(handler, disposeHandler: false);
        http.Timeout = Timeout.InfiniteTimeSpan; // el límite va por intento (abajo)
        SendResult last = new(SendOutcome.NoConnection);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (attempt > 0)
            {
                try { await Task.Delay(retryDelay ?? RetryDelay, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return new SendResult(SendOutcome.Cancelled); }
            }
            last = await TryOnce(http, url!, gzipJson, code, userAgent, attemptTimeout ?? AttemptTimeout, ct).ConfigureAwait(false);
            if (!ShouldRetry(last)) return last;
        }
        return last;
    }

    static bool ShouldRetry(SendResult r) =>
        r.Outcome is SendOutcome.NoConnection or SendOutcome.Timeout
        || (r.Outcome == SendOutcome.ServerError && r.Status is >= 500 or 408);

    static async Task<SendResult> TryOnce(HttpClient http, string url, byte[] body, string code, string userAgent, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            var content = new ByteArrayContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            content.Headers.ContentEncoding.Add("gzip");
            req.Content = content;
            req.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            req.Headers.TryAddWithoutValidation("X-SP4-Informe", code);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token).ConfigureAwait(false);
            int status = (int)resp.StatusCode;
            string text = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                string? got = ReadCode(text);
                return got != null ? new SendResult(SendOutcome.Sent, got, status) : new SendResult(SendOutcome.ServerError, null, status, "respuesta sin código");
            }
            var outcome = resp.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => SendOutcome.TooMany,
                HttpStatusCode.RequestEntityTooLarge => SendOutcome.TooBig,
                _ => SendOutcome.ServerError,
            };
            return new SendResult(outcome, null, status, Short(text));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return new SendResult(SendOutcome.Cancelled); }
        catch (OperationCanceledException) { return new SendResult(SendOutcome.Timeout); }
        catch (HttpRequestException ex) { return new SendResult(SendOutcome.NoConnection, Detail: ex.Message); }
        catch (IOException ex) { return new SendResult(SendOutcome.NoConnection, Detail: ex.Message); }
    }

    /// <summary>{"ok": true, "codigo": "SP4-7K2Q"} → el código (null si no está o no es válido).</summary>
    public static string? ReadCode(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("codigo", out var c) && c.ValueKind == JsonValueKind.String
                && ReportCode.IsValid(c.GetString()))
                return c.GetString();
        }
        catch (JsonException) { }
        return null;
    }

    static string Short(string s) => s.Length <= 200 ? s : s[..200];
}
