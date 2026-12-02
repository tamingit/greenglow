using GreenGlow.Extensions;

namespace GreenGlow.SampleExtension;

/// <summary>Placeholder behaviour for tests: on the fake IBM i's main menu, it logs, reads the screen and presses Enter.</summary>
public sealed class SampleExtension : IExtension
{
    public async Task OnTriggerAsync(ITrigger trigger, CancellationToken cancel)
    {
        trigger.Log($"Sample saw {trigger.Screen}: {trigger.Current.Text(1, 34, 15).Trim()}");
        await trigger.PressAsync("Enter", cancel);
    }
}
