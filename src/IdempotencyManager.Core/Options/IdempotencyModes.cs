namespace IdempotencyManager.Options;

/// <summary>Qué responder cuando llega un reintento de una petición que ya terminó.</summary>
public enum CompletedRequestMode
{
    /// <summary>Repite status, headers y body guardados, más el header <c>Idempotent-Replayed: true</c>.</summary>
    ReplayResponse = 0,

    /// <summary>Devuelve 303 See Other con el <c>Location</c> guardado; si no hay Location, repite la respuesta.</summary>
    ReturnLocation = 1,
}

/// <summary>Qué responder cuando llega un reintento mientras la petición original sigue en curso.</summary>
public enum InProgressMode
{
    /// <summary>409 Conflict inmediato con <c>Retry-After</c>.</summary>
    Conflict = 0,

    /// <summary>Espera hasta <c>WaitTimeout</c> a que termine y devuelve su respuesta; si no termina, 409.</summary>
    Wait = 1,

    /// <summary>202 Accepted con <c>Retry-After</c>, para operaciones largas.</summary>
    Accepted = 2,
}

/// <summary>Qué responder cuando la misma key llega con una petición distinta.</summary>
public enum MismatchMode
{
    /// <summary>422 Unprocessable Entity.</summary>
    UnprocessableEntity = 0,

    /// <summary>409 Conflict.</summary>
    Conflict = 1,
}
