using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>Small window in the corner, over the others but without taking the keyboard from who is writing or playing.</summary>
internal class CornerWindow : Window
{
    protected CornerWindow()
    {
        Title = "Sensor Plus";
        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        CanResize = false;
        SizeToContent = SizeToContent.Height;
        Width = 400;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        SizeChanged += (_, _) => Corner();
    }

    private void Corner()
    {
        if (Screens.Primary is { } s)
        {
            Position = new PixelPoint(
                s.WorkingArea.Right - (int)((Bounds.Width + 16) * s.Scaling),
                s.WorkingArea.Bottom - (int)((Bounds.Height + 16) * s.Scaling));
        }
    }

    protected static Border Frame(IBrush colour, string title, Control middle, params Control[] buttons)
    {
        TextBlock head = Look.Text(title, "h2");
        head.Foreground = colour;
        return new Border
        {
            Background = Look.Panel,
            BorderBrush = colour,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 14),
            Child = Look.Column(10, head, middle, Look.Buttons(buttons)),
        };
    }
}

/// <summary>The alarms there are now.</summary>
internal sealed class AlarmWindow : CornerWindow
{
    /// <summary>Opens, refreshes or closes the window, by the alarms there are now.</summary>
    public static AlarmWindow? Tell(AlarmWindow? open, Keeper keeper, Engine engine, MainWindow main)
    {
        IReadOnlyList<AlarmEvent> active = keeper.Active;
        if (active.Count == 0 || keeper.Quiet || !engine.Ask(s => s.AlarmWindow))
        {
            open?.Close();
            return null;
        }
        AlarmWindow w = open is { IsVisible: true } ? open : new AlarmWindow();
        w.Content = Body(active, w.Close, () =>
        {
            main.BringUp();
            main.Go(0);
            main.Choose(active[0].Id);
            w.Close();
        }, () =>
        {
            keeper.QuietFor(TimeSpan.FromHours(1));
            w.Close();
        });
        if (!w.IsVisible)
        {
            w.Show();
        }
        return w;
    }

    internal static string Sentence(AlarmEvent e)
    {
        string value = Look.Number(e.Value, e.Kind, e.Unit);
        string limit = Look.Number(e.Limit, e.Kind, e.Unit);
        return e.TooLow
            ? L.T($"{e.Name}: {value}, sotto il minimo di {limit}", $"{e.Name}: {value}, below the minimum of {limit}")
            : L.T($"{e.Name}: {value}, oltre il limite di {limit}", $"{e.Name}: {value}, above the limit of {limit}");
    }

    internal static Border Body(IReadOnlyList<AlarmEvent> active, Action close, Action show, Action quiet)
    {
        StackPanel list = Look.Column(4);
        foreach (AlarmEvent e in active.Take(4))
        {
            list.Children.Add(Look.Text(Sentence(e), null, true));
        }
        if (active.Count > 4)
        {
            list.Children.Add(Look.Text(L.T($"e altri {active.Count - 4}", $"and {active.Count - 4} more"), "dim"));
        }
        return Frame(Look.Bad, L.T("Allarme", "Alarm"), list,
            Look.Button(L.T("Mostra", "Show"), show, "primary"),
            Look.Button(L.T("Silenzia per un'ora", "Quiet for an hour"), quiet),
            Look.Button(L.T("Chiudi", "Close"), close));
    }
}
