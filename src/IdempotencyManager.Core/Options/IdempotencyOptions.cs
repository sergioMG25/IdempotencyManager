namespace IdempotencyManager.Options;

/// <summary>Configuración global. Cada endpoint puede sobrescribir parte de ella con <c>[Idempotent]</c>.</summary>
public sealed class IdempotencyOptions
{
    /// <summary>Header de donde se lee la key. Predeterminado: <c>Idempotency-Key</c>.</summary>
    public string IdempotencyKeyHeader { get; set; } = "Idempotency-Key";

    /// <summary>Header que se agrega a las respuestas repetidas. Predeterminado: <c>Idempotent-Replayed</c>.</summary>
    public string ReplayedHeader { get; set; } = "Idempotent-Replayed";

    /// <summary>Tiempo que se conserva una respuesta completada. Predeterminado: 24 horas.</summary>
    public TimeSpan Expiration { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Tiempo máximo que una petición puede tener la key bloqueada mientras se ejecuta. Si el proceso se cae,
    /// la key se libera sola al pasar este tiempo. Predeterminado: 30 segundos.
    /// </summary>
    public TimeSpan LockTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public CompletedRequestMode OnCompleted { get; set; } = CompletedRequestMode.ReplayResponse;

    public InProgressMode OnInProgress { get; set; } = InProgressMode.Conflict;

    /// <summary>Tiempo máximo de espera cuando <see cref="OnInProgress"/> es <see cref="InProgressMode.Wait"/>.</summary>
    public TimeSpan WaitTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Cada cuánto se consulta el store mientras se espera.</summary>
    public TimeSpan WaitPollInterval { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Valor del header <c>Retry-After</c> en respuestas 409 y 202.</summary>
    public TimeSpan RetryAfter { get; set; } = TimeSpan.FromSeconds(1);

    public MismatchMode OnBodyMismatch { get; set; } = MismatchMode.UnprocessableEntity;

    /// <summary>Si es <c>true</c>, una respuesta 5xx no se guarda y la key se libera para permitir el reintento.</summary>
    public bool ReleaseKeyOnServerError { get; set; } = true;

    /// <summary>Si es <c>true</c>, un endpoint idempotente sin key responde 400. Si es <c>false</c>, se ejecuta sin protección.</summary>
    public bool RequireKey { get; set; } = true;

    /// <summary>
    /// Si es <c>true</c>, se protegen todos los endpoints con un método de <see cref="Methods"/>, aunque no tengan
    /// <c>[Idempotent]</c>. Si es <c>false</c> (predeterminado), solo los endpoints marcados.
    /// </summary>
    public bool ApplyToAllEndpoints { get; set; }

    /// <summary>Métodos HTTP protegidos. Predeterminado: POST y PATCH.</summary>
    public ISet<string> Methods { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "POST", "PATCH" };

    /// <summary>Si es <c>true</c>, la key se combina con método y ruta, así la misma key en dos endpoints no choca.</summary>
    public bool ScopeKeyByRoute { get; set; } = true;

    /// <summary>
    /// Función opcional para aislar keys por cliente o tenant (por ejemplo, el id del usuario autenticado).
    /// Recibe el <c>HttpContext</c> como <see cref="object"/> para no acoplar el núcleo a ASP.NET Core.
    /// </summary>
    public Func<object, string?>? ClientScopeResolver { get; set; }

    /// <summary>Longitud máxima de la key. Predeterminado: 255.</summary>
    public int MaxKeyLength { get; set; } = 255;

    /// <summary>Tamaño máximo del body de respuesta que se guarda. Si se excede, la key se libera. Predeterminado: 1 MB.</summary>
    public int MaxResponseBodySize { get; set; } = 1024 * 1024;

    /// <summary>Headers de respuesta que no se guardan ni se repiten.</summary>
    public ISet<string> ExcludedResponseHeaders { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Date", "Server", "Transfer-Encoding", "Connection", "Content-Length", "Set-Cookie", "Keep-Alive",
    };
}
