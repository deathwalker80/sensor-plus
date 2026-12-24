using SensorPlus.Core;

namespace SensorPlus;

/// <summary>The page for the network, together with the door it needs in the firewall of Windows.</summary>
internal sealed class WebLink(Engine engine, WebMonitor monitor) : IDisposable
{
    private readonly object _lock = new();

    public WebMonitor Monitor => monitor;

    /// <summary>What the firewall answered, when it said no.</summary>
    public string? Closed { get; private set; }

    /// <summary>Windows takes this network for a public one, where the page stays shut.</summary>
    public bool Public { get; private set; }

    /// <summary>On any thread, when something changed.</summary>
    public event Action? Changed;

    /// <summary>After a change of the settings, and once at the start.</summary>
    public Task Apply(bool start = false) => Task.Run(() =>
    {
        (bool on, int port) = engine.Ask(s => (s.Web, s.WebPort));
        // off from the beginning: there is nothing to open or to shut
        if (start && !on)
        {
            return;
        }
        lock (_lock)
        {
            (on, port) = engine.Ask(s => (s.Web, s.WebPort));
            monitor.Follow();
            Closed = null;
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    Closed = WindowsTools.Firewall(on && monitor.Running ? port : null);
                    Public = on && WindowsTools.PublicNetwork();
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    Closed = e.Message;
                }
            }
        }
        Changed?.Invoke();
    });

    public void Dispose() => monitor.Dispose();
}
