using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>In the settings: the health of this PC for the browsers of the network.</summary>
internal static class WebCard
{
    public static StackPanel Make(MainWindow window, Settings settings, bool preview, Action<bool> turned)
    {
        TextBlock state = Look.Text("", null, true);
        TextBlock note = Look.Text("", null, true);
        note.Foreground = Look.Warn;
        note.IsVisible = false;
        string address = "";
        Button open = null!;
        Button copy = null!;
        StackPanel choices = null!;

        void Apply(Action<Settings> change)
        {
            window.Engine.Change(change);
            Tell();
            window.Web?.Apply();
        }

        var port = new TextBox { Text = settings.WebPort.ToString(CultureInfo.InvariantCulture), MaxLength = 5, Width = 130 };
        Done(port, () =>
        {
            if (int.TryParse(port.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is >= 1024 and <= 65535)
            {
                if (n != settings.WebPort)
                {
                    Apply(s => s.WebPort = n);
                }
            }
            port.Text = settings.WebPort.ToString(CultureInfo.InvariantCulture);
        });
        var ports = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        ports.Children.Add(Look.Text(L.T("Porta (da 1024 a 65535)", "Port (1024 to 65535)")));
        ports.Children.Add(port.At(1));

        var password = new TextBox { PasswordChar = '•', MaxLength = 100, Width = 130 };
        Button forget = Look.Button(L.T("Togli la password", "Remove the password"), () => { });
        void Kept()
        {
            password.Text = "";
            password.Watermark = settings.WebPassword == null ? L.T("nessuna", "none") : L.T("impostata", "set");
            forget.IsVisible = settings.WebPassword != null;
        }
        Done(password, () =>
        {
            if (password.Text is { Length: > 0 } text)
            {
                string kept = WebGate.Keep(text);
                window.Engine.Change(s => s.WebPassword = kept);
                Kept();
            }
        });
        forget.Click += (_, _) =>
        {
            window.Engine.Change(s => s.WebPassword = null);
            Kept();
        };
        Kept();
        var passwords = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        passwords.Children.Add(Look.Text("Password"));
        passwords.Children.Add(password.At(1));

        open = Look.Button(L.T("Apri la pagina", "Open the page"), () => WindowsTools.OpenPage($"http://localhost:{settings.WebPort}/"), "primary");
        copy = Look.Button(L.T("Copia l'indirizzo", "Copy the address"), () => { });
        copy.Click += async (_, _) =>
        {
            if (address.Length > 0 && TopLevel.GetTopLevel(copy)?.Clipboard is { } board)
            {
                await board.SetTextAsync(address);
                copy.Content = L.T("Copiato", "Copied");
            }
        };
        var buttons = Look.Buttons(open, copy, forget);
        choices = Look.Column(8, ports, passwords,
            Look.Text(L.T("Senza password la apre chiunque sia nella tua rete. Viaggia in chiaro: non usarne una che usi altrove.",
                "Without a password anyone in your network can open it. It is not encrypted on its way: do not use one you use elsewhere."), "dim", true),
            state, note, buttons);

        void Tell()
        {
            choices.IsVisible = settings.Web;
            if (!settings.Web)
            {
                return;
            }
            string? problem = window.Web?.Monitor.Problem;
            bool on = preview || window.Web?.Monitor.Running == true;
            IReadOnlyList<string> where = preview ? [$"http://deathcoding:{settings.WebPort}/", $"http://192.168.2.3:{settings.WebPort}/"] : on ? WebMonitor.Addresses(settings.WebPort) : [];
            // the number works from phones too, that often do not find a PC by name
            address = where.Count > 0 ? where[^1] : "";
            if (where.Count > 1)
            {
                address = where[1];
            }
            state.Text = problem != null ? L.T("Non parte, prova un'altra porta: ", "It does not start, try another port: ") + problem
                : on ? L.T("Dagli altri PC e dal telefono:", "From other PCs and from the phone:") + "\n" + string.Join("\n", where)
                : L.T("Si sta accendendo...", "Starting...");
            state.Foreground = problem != null ? Look.Bad : on ? Look.Good : Look.Dim;
            open.IsEnabled = copy.IsEnabled = on;
            note.Text = window.Web is { Closed: { } no } ? L.T("Il firewall di Windows non si è aperto: ", "The firewall of Windows did not open: ") + no
                : window.Web is { Public: true } ? L.T("Windows considera pubblica questa rete e tiene chiusa la pagina: impostala come privata nelle proprietà della rete.",
                    "Windows takes this network for a public one and keeps the page shut: set it as private in the properties of the network.") : "";
            note.IsVisible = note.Text.Length > 0;
        }
        if (window.Web is { } web)
        {
            web.Changed += () => Dispatcher.UIThread.Post(Tell);
        }
        Tell();
        return Look.Column(8, Look.Text(L.T("Salute del PC dalla rete", "Health of the PC from the network"), "h2"),
            Look.Check(L.T("Mostrala in una pagina web della rete locale", "Show it in a web page of the local network"), settings.Web, on =>
            {
                Apply(s => s.Web = on);
                turned(on);
            }),
            Look.Text(L.T("Si apre col browser, anche dal telefono. Si guarda soltanto: da lì non si cambia niente, e da internet non risponde.",
                "It opens in a browser, on the phone too. It can only be looked at: nothing can be changed from there, and it does not answer to the internet."), "dim", true),
            choices);
    }

    private static void Done(TextBox box, Action done)
    {
        box.LostFocus += (_, _) => done();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                done();
            }
        };
    }
}
