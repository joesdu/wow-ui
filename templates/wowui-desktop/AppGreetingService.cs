namespace WowUIApp;

/// <summary>Example DI service injected into <see cref="MainView"/>.</summary>
public sealed class AppGreetingService
{
    public string FormatCounter(int count) => count switch
    {
        0 => "Native GPU window ready — click the button or press F12 in Debug to inspect.",
        1 => "Clicked 1 time via fine-grained Signal<int>.",
        _ => $"Clicked {count} times via fine-grained Signal<int>."
    };
}
