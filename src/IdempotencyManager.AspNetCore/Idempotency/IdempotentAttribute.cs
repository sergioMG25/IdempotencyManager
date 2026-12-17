using IdempotencyManager.Abstractions;
using IdempotencyManager.Options;

namespace IdempotencyManager.AspNetCore.Idempotency;

/// <summary>
/// Marca un endpoint (controlador, acción o minimal API) como idempotente. Las propiedades que no se asignen
/// toman el valor global de <see cref="IdempotencyOptions"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class IdempotentAttribute : Attribute
{
    private InProgressMode? _onInProgress;
    private CompletedRequestMode? _onCompleted;
    private MismatchMode? _onBodyMismatch;
    private bool? _requireKey;

    public InProgressMode OnInProgress
    {
        get => _onInProgress ?? InProgressMode.Conflict;
        set => _onInProgress = value;
    }

    public CompletedRequestMode OnCompleted
    {
        get => _onCompleted ?? CompletedRequestMode.ReplayResponse;
        set => _onCompleted = value;
    }

    public MismatchMode OnBodyMismatch
    {
        get => _onBodyMismatch ?? MismatchMode.UnprocessableEntity;
        set => _onBodyMismatch = value;
    }

    public bool RequireKey
    {
        get => _requireKey ?? true;
        set => _requireKey = value;
    }

    /// <summary>Minutos que se conserva la respuesta. 0 = valor global.</summary>
    public int ExpirationMinutes { get; set; }

    /// <summary>Segundos de espera cuando <see cref="OnInProgress"/> es <c>Wait</c>. 0 = valor global.</summary>
    public int WaitTimeoutSeconds { get; set; }

    internal InProgressMode ResolveInProgress(IdempotencyOptions options) => _onInProgress ?? options.OnInProgress;

    internal CompletedRequestMode ResolveCompleted(IdempotencyOptions options) => _onCompleted ?? options.OnCompleted;

    internal MismatchMode ResolveMismatch(IdempotencyOptions options) => _onBodyMismatch ?? options.OnBodyMismatch;

    internal bool ResolveRequireKey(IdempotencyOptions options) => _requireKey ?? options.RequireKey;

    internal IdempotencyRequestOptions ToRequestOptions() => new()
    {
        OnInProgress = _onInProgress,
        Expiration = ExpirationMinutes > 0 ? TimeSpan.FromMinutes(ExpirationMinutes) : null,
        WaitTimeout = WaitTimeoutSeconds > 0 ? TimeSpan.FromSeconds(WaitTimeoutSeconds) : null,
    };
}

/// <summary>Excluye un endpoint cuando <see cref="IdempotencyOptions.ApplyToAllEndpoints"/> está activo.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class SkipIdempotencyAttribute : Attribute;
