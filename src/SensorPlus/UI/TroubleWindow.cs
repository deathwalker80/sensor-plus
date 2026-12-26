using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>Something of the hardware got worse: told once, in the corner.</summary>
internal sealed class TroubleWindow : CornerWindow
{
    public static void Tell(IReadOnlyList<Trouble> news, MainWindow main)
    {
        if (!main.Engine.Ask(s => s.AlarmWindow))
        {
            return;
        }
        var w = new TroubleWindow();
        w.Content = Body(news, () =>
        {
            main.BringUp();
            main.Go(news[0].OfDisk ? 1 : 2);
            w.Close();
        }, w.Close);
        w.Show();
    }

    internal static string Sentence(Trouble t) => t.Code switch
    {
        "disk-damage" => L.T($"{t.Name}: blocchi danneggiati da {t.From:0} a {t.To:0}", $"{t.Name}: damaged blocks from {t.From:0} to {t.To:0}"),
        "disk-spare" => L.T($"{t.Name}: riserva scesa dal {t.From:0} al {t.To:0}%", $"{t.Name}: spare down from {t.From:0} to {t.To:0}%"),
        "disk-life" => L.T($"{t.Name}: vita residua scesa al {t.To:0}%", $"{t.Name}: life left down to {t.To:0}%"),
        _ => (t.Severe ? L.T("Errore hardware grave", "Serious hardware error") : L.T("Errori hardware corretti", "Corrected hardware errors"))
            + t.Code switch
            {
                "whea-cpu" => L.T(", processore: ", ", processor: "),
                "whea-memory" => ", RAM: ",
                "whea-pcie" => L.T(", schede o dischi PCIe: ", ", PCIe cards or disks: "),
                _ => ": ",
            } + t.Count,
    };

    internal static Border Body(IReadOnlyList<Trouble> news, Action show, Action close)
    {
        StackPanel list = Look.Column(6);
        foreach (Trouble t in news.OrderByDescending(t => t.Severe).ThenByDescending(t => t.OfDisk).Take(4))
        {
            list.Children.Add(Look.Text(Sentence(t), null, true));
        }
        if (news.Count > 4)
        {
            list.Children.Add(Look.Text(L.T($"e altri {news.Count - 4}", $"and {news.Count - 4} more"), "dim"));
        }
        list.Children.Add(Look.Text(news.Any(t => t.OfDisk)
            ? L.T("Tieni una copia dei dati di questo disco: se il numero continua a crescere va cambiato.", "Keep a copy of the data of this disk: if the number keeps growing it has to be replaced.")
            : L.T("Li segnala Windows. Se tornano spesso, prova senza overclock o EXPO e controlla che schede e cavi siano ben inseriti.",
                "Windows tells them. If they come back often, try without overclock or EXPO and check that cards and cables are well in place."), "dim", true));
        return Frame(Look.Warn, L.T("Qualcosa è peggiorato", "Something got worse"), list,
            Look.Button(L.T("Mostra", "Show"), show, "primary"), Look.Button(L.T("Chiudi", "Close"), close));
    }
}

/// <summary>The seconds left before the PC turns off, and the button that stops it. Shown also when the windows of the alarms are off.</summary>
internal sealed class RescueWindow : CornerWindow
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    public static RescueWindow? Tell(RescueWindow? open, Keeper.Countdown? count, Keeper keeper)
    {
        open?.Close();
        if (count == null)
        {
            return null;
        }
        var w = new RescueWindow();
        TextBlock left = Look.Text("");
        w.Content = Body(count, left, () =>
        {
            string? problem = keeper.StopRescue();
            if (problem == null || count.Problem != null)
            {
                w.Close();
            }
            else
            {
                w._timer.Stop();
                left.Text = problem;
            }
        });
        void Tick() => left.Text = Seconds(count.Off - DateTime.Now);
        w._timer.Tick += (_, _) => Tick();
        w.Closed += (_, _) => w._timer.Stop();
        Tick();
        w._timer.Start();
        w.Show();
        return w;
    }

    internal static string Seconds(TimeSpan left) => L.T($"Il PC si spegne fra {Math.Max(0, Math.Ceiling(left.TotalSeconds)):0} secondi", $"The PC turns off in {Math.Max(0, Math.Ceiling(left.TotalSeconds)):0} seconds");

    internal static Border Body(Keeper.Countdown count, TextBlock left, Action stop)
    {
        left.FontSize = 17;
        left.FontWeight = FontWeight.SemiBold;
        left.TextWrapping = TextWrapping.Wrap;
        StackPanel middle = Look.Column(6, Look.Text(L.T($"{count.Pump} è ferma e la CPU è a {count.Temperature:0}°C.", $"{count.Pump} has stopped and the CPU is at {count.Temperature:0}°C."), null, true));
        if (count.Problem == null)
        {
            middle.Children.Add(left);
            middle.Children.Add(Look.Text(L.T("Salva quello che stai facendo. Se la pompa riparte, lo spegnimento si annulla da solo.",
                "Save what you are doing. If the pump starts again, the PC stays on."), "dim", true));
        }
        else
        {
            middle.Children.Add(Look.Text(L.T("Windows non accetta lo spegnimento, spegni tu: ", "Windows does not take the shutdown, turn it off yourself: ") + count.Problem, null, true));
        }
        return Frame(Look.Bad, L.T("Pompa ferma", "Pump stopped"), middle, Look.Button(count.Problem == null ? L.T("Non spegnere", "Do not turn off") : L.T("Chiudi", "Close"), stop, "primary"));
    }
}
