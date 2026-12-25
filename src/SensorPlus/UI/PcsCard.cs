using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>In the settings: the other PCs shown together with this one in one web page.</summary>
internal static class PcsCard
{
    /// <summary>For the screens of the preview: the state of the PCs, invented.</summary>
    public static Func<OtherPc, PcState>? Pretend { get; set; }

    public static StackPanel Make(MainWindow window, Settings settings, bool preview)
    {
        StackPanel rows = Look.Column(6);
        TextBlock state = Look.Text("", "dim", true);
        state.IsVisible = false;
        var address = new TextBox { Watermark = L.T("nome o indirizzo", "name or address"), MaxLength = 100 };
        var password = new TextBox { PasswordChar = '•', Watermark = L.T("password, se c'è", "password, if any"), MaxLength = 100 };
        Button search = null!;
        Button open = null!;

        void Say(string text, IBrush brush)
        {
            (state.Text, state.Foreground, state.IsVisible) = (text, brush, text.Length > 0);
        }

        void Change(Action<List<OtherPc>> change)
        {
            window.Engine.Change(s => change(s.WebPcs));
            window.Web?.Monitor.Others.Forget();
            Fill();
        }

        static void Put(List<OtherPc> list, OtherPc pc)
        {
            int at = list.FindIndex(p => p.Address.Equals(pc.Address, StringComparison.OrdinalIgnoreCase)
                || (p.Name != null && p.Name.Equals(pc.Name, StringComparison.OrdinalIgnoreCase)));
            if (at >= 0)
            {
                pc.Name ??= list[at].Name;
                list[at] = pc;
            }
            else if (list.Count < OtherPcs.Most)
            {
                list.Add(pc);
            }
        }

        static (string, IBrush) Told(PcState? s) => s switch
        {
            null => ("...", Look.Dim),
            { Answer: PcAnswer.Password } => (L.T("serve la password", "password needed"), Look.Warn),
            { Answer: PcAnswer.Stranger } => (L.T("lì non c'è Sensor Plus", "no Sensor Plus there"), Look.Warn),
            { Answer: PcAnswer.Lost } => (L.T("non risponde", "no answer"), Look.Dim),
            { Health.State: "alarm" } => (L.T("in allarme", "in alarm"), Look.Bad),
            { Health.State: "warning" } => (L.T("da controllare", "needs a look"), Look.Warn),
            _ => (L.T("risponde", "answers"), Look.Good),
        };

        void Fill()
        {
            rows.Children.Clear();
            open.IsVisible = settings.WebPcs.Count > 0;
            foreach (OtherPc pc in settings.WebPcs.ToList())
            {
                TextBlock name = Look.Text(pc.Name ?? pc.Address);
                TextBlock where = Look.Text(pc.Address, "dim");
                where.FontSize = 12;
                where.IsVisible = pc.Name != null;
                TextBlock how = Look.Text("");
                how.FontSize = 12;
                void Show(PcState? s) => (how.Text, how.Foreground) = Told(s);
                Button remove = Look.Button(L.T("Togli", "Remove"), () => Change(l => l.RemoveAll(p => p.Address == pc.Address)), "chip");
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 10 };
                row.Children.Add(Look.Column(0, name, where));
                row.Children.Add(how.At(1));
                row.Children.Add(remove.At(2));
                ToolTip.SetTip(row, L.T("Premi per cambiare la password", "Press to change the password"));
                name.PointerPressed += (_, _) =>
                {
                    address.Text = pc.Address;
                    password.Focus();
                };
                rows.Children.Add(row);
                Show(Pretend?.Invoke(pc));
                if (!preview && window.Web is { } web)
                {
                    _ = Task.Run(async () =>
                    {
                        PcState s = await web.Monitor.Others.One(pc);
                        Dispatcher.UIThread.Post(() => Show(s));
                    });
                }
            }
        }

        async void Add()
        {
            string? clean = OtherPcs.Clean(address.Text ?? "");
            if (clean == null || (address.Text ?? "").Trim().Length == 0)
            {
                Say(L.T("Scrivi il nome del PC o il suo indirizzo nella rete di casa o d'ufficio.", "Write the name of the PC, or its address in the network of the house or the office."), Look.Warn);
                return;
            }
            var pc = new OtherPc { Address = clean, Password = password.Text is { Length: > 0 } p ? Sealed.Close(p) : settings.WebPcs.FirstOrDefault(o => o.Address == clean)?.Password };
            Say(L.T("Chiedo a ", "Asking ") + clean + "...", Look.Dim);
            PcState? s = window.Web is { } web ? await Task.Run(() => web.Monitor.Others.One(pc)) : null;
            pc.Name = s?.Health?.Pc;
            Change(l => Put(l, pc));
            password.Text = "";
            if (s?.Answer == PcAnswer.Ok)
            {
                address.Text = "";
                Say(L.T("Aggiunto: ", "Added: ") + (pc.Name ?? clean), Look.Good);
            }
            else if (s?.Answer == PcAnswer.Password)
            {
                Say(L.T("Vuole la sua password: scrivila qui sopra e premi ancora Aggiungi.", "It wants its password: write it above and press Add again."), Look.Warn);
            }
            else
            {
                Say(L.T("Aggiunto, ma ora non risponde. Su quel PC Sensor Plus va aperto, con la pagina web accesa.",
                    "Added, but it does not answer now. On that PC Sensor Plus must be open, with its web page on."), Look.Warn);
            }
        }

        search = Look.Button(L.T("Cerca nella rete", "Search the network"), async () =>
        {
            if (window.Web is not { } web)
            {
                return;
            }
            search.IsEnabled = false;
            Say(L.T("Cerco, qualche secondo...", "Searching, a few seconds..."), Look.Dim);
            IReadOnlyList<PcState> found = await Task.Run(() => web.Monitor.Others.Search(settings.WebPort));
            List<PcState> fresh = found.Where(f => !settings.WebPcs.Any(p => p.Address == f.Address || (p.Name != null && p.Name == f.Health?.Pc))).ToList();
            if (fresh.Count > 0)
            {
                Change(l => fresh.ForEach(f => Put(l, new OtherPc { Address = f.Address, Name = f.Health?.Pc })));
            }
            Say(fresh.Count > 0 ? L.T($"Trovati e aggiunti: {fresh.Count}", $"Found and added: {fresh.Count}")
                : found.Count > 0 ? L.T("Nessun altro, oltre a quelli già in elenco.", "No others, besides those already in the list.")
                : L.T("Nessuno risponde. Sugli altri PC Sensor Plus va aperto, con la pagina web accesa.", "Nobody answers. On the other PCs Sensor Plus must be open, with its web page on."),
                fresh.Count > 0 ? Look.Good : Look.Dim);
            search.IsEnabled = true;
        });
        open = Look.Button(L.T("Apri la pagina di tutti", "Open the page of all"), () => WindowsTools.OpenPage($"http://localhost:{settings.WebPort}/pcs"), "primary");

        foreach (TextBox b in new[] { address, password })
        {
            b.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    Add();
                }
            };
        }
        var entry = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*"), ColumnSpacing = 8 };
        entry.Children.Add(address);
        entry.Children.Add(password.At(1));
        Fill();
        return Look.Column(8, Look.Text(L.T("Tutti i PC insieme", "All the PCs together"), "h2"),
            Look.Text(L.T("Una pagina sola con questo PC e gli altri che hanno Sensor Plus con la pagina web accesa. Chi apre questa vede il riassunto di tutti.",
                "One page with this PC and the others that have Sensor Plus with its web page on. Who opens it sees the summary of all."), "dim", true),
            rows, entry, state, Look.Buttons(open, Look.Button(L.T("Aggiungi", "Add"), Add), search));
    }
}
