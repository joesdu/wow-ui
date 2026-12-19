using Microsoft.Extensions.Logging;

namespace WowUI.Demo.QuickStart;

/// <summary>Plain application service resolved from dependency injection.</summary>
public sealed partial class GreetingService(ILogger<GreetingService> logger)
{
    public string Greet(int clicks)
    {
        LogClicked(clicks);
        return clicks == 1 ? "Clicked once." : $"Clicked {clicks} times.";
    }

    [LoggerMessage(LogLevel.Debug, "Button clicked {Clicks} times")]
    private partial void LogClicked(int clicks);
}
