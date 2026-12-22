namespace IdempotencyManager.PaymentsDemo;

internal static class Program
{
    /// <summary>Devuelve 0 si todos los escenarios dieron el resultado esperado y 1 si alguno falló.</summary>
    private static async Task<int> Main() =>
        await DemoRunner.RunAsync(Console.Out) ? 0 : 1;
}
