using IdempotencyManager.PaymentsDemo;

namespace IdempotencyManager.Tests;

public sealed class PaymentsDemoTests
{
    [Fact]
    public async Task All_demo_scenarios_pass()
    {
        var output = new StringWriter();
        Assert.True(await DemoRunner.RunAsync(output), output.ToString());
    }
}
