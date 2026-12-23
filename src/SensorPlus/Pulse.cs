using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Rendering;
using Avalonia.Threading;

namespace SensorPlus;

/// <summary>
/// Avalonia draws from a timer that goes on 60 times a second for as long as the program runs, also with nothing to draw. Here it
/// goes on while a window of the program is open, or the panel has something new to show; for the rest of the time it beats once
/// a second, so that nothing can wait for it forever. If a later Avalonia had other names inside, it would simply go on as usual.
/// </summary>
internal static class Pulse
{
    private static readonly HashSet<Window> Open = [];
    private static DefaultRenderTimer? _timer;
    private static MethodInfo? _start;
    private static MethodInfo? _stop;
    private static Action<TimeSpan>? _beat;
    private static Timer? _slow;
    private static DispatcherTimer? _end;
    private static bool _fast = true;

    /// <summary>On the UI thread, at the start.</summary>
    public static void Follow(Window panelless)
    {
        const BindingFlags own = BindingFlags.Instance | BindingFlags.NonPublic;
        _timer = AvaloniaLocator.Current.GetService(typeof(IRenderTimer)) as DefaultRenderTimer;
        _start = typeof(DefaultRenderTimer).GetMethod("Start", own, []);
        _stop = typeof(DefaultRenderTimer).GetMethod("Stop", own, []);
        MethodInfo? beat = typeof(DefaultRenderTimer).GetMethod("InternalTick", own, [typeof(TimeSpan)]);
        if (_timer == null || _start == null || _stop == null || beat == null || !OperatingSystem.IsWindows())
        {
            _timer = null;
            return;
        }
        _beat = beat.CreateDelegate<Action<TimeSpan>>(_timer);
        _slow = new Timer(_ => _beat(TimeSpan.FromMilliseconds(Environment.TickCount64)), null, Timeout.Infinite, Timeout.Infinite);
        _end = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Background, (_, _) => Settle());
        // every window: also the menu near the clock, which is one
        Window.WindowOpenedEvent.AddClassHandler(typeof(Window), (o, _) => Seen((Window)o!, true));
        Window.WindowClosedEvent.AddClassHandler(typeof(Window), (o, _) => Seen((Window)o!, false));
        panelless.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.IsVisibleProperty || e.Property == Window.WindowStateProperty)
            {
                Seen(panelless, panelless.IsVisible);
            }
        };
        Soon();
    }

    private static void Seen(Window w, bool open)
    {
        if (w is UI.PanelWindow)
        {
            Soon();
            return;
        }
        if (open)
        {
            Open.Add(w);
        }
        else
        {
            Open.Remove(w);
        }
        Soon();
    }

    /// <summary>Something is about to be drawn.</summary>
    public static void Soon()
    {
        if (_timer == null)
        {
            return;
        }
        if (!_fast)
        {
            _fast = true;
            _slow!.Change(Timeout.Infinite, Timeout.Infinite);
            _start!.Invoke(_timer, null);
        }
        _end!.Stop();
        _end.Start();
    }

    private static void Settle()
    {
        _end!.Stop();
        if (_fast && !Open.Any(w => w.IsVisible && w.WindowState != WindowState.Minimized))
        {
            _fast = false;
            _stop!.Invoke(_timer, null);
            _slow!.Change(1000, 1000);
        }
    }
}
