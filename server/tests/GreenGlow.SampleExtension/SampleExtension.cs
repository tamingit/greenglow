using GreenGlow.Extensions;

namespace GreenGlow.SampleExtension;

/// <summary>Placeholder behaviour for tests: on the fake IBM i's STRPCCMD screen, it logs and presses Enter.</summary>
public sealed class SampleExtension : IExtension
{
    public async Task OnTriggerAsync(ITrigger trigger, CancellationToken cancel)
    {
        trigger.Log($"Sample saw {trigger.Screen}");
        await trigger.PressAsync("Enter", cancel);
    }
}
