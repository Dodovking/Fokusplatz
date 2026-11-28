using Fokusplatz.Core;

namespace Fokusplatz.Gui;

public sealed class MainForm : Form
{
    private readonly Store _store;
    private readonly ActivityLog _log;
    private readonly string? _dataDirArg;
    private readonly Panel _header = new() { Dock = DockStyle.Top };
    private readonly Label _title = Make.Label("Fokusplatz", Ui.Title);
    private readonly Label _subtitle = Make.Label("", Ui.Base, muted: true);
    private readonly FlatButton _new = new("+ Neuer Arbeitsplatz", ButtonKind.Primary);
    private readonly FlatButton _settings = new("Einstellungen", ButtonKind.Ghost);
    private readonly FlatButton _update = new("Updates", ButtonKind.Ghost);
    private readonly Panel _banner = new() { Dock = DockStyle.Top, Visible = false };
    private readonly Label _bannerText = Make.Label("", Ui.Bold);
    private readonly FlatButton _bannerInstall = new("Jetzt aktualisieren", ButtonKind.Primary);
    private readonly FlatButton _bannerLater = new("Später", ButtonKind.Ghost);
    private readonly Panel _tabBar = new() { Dock = DockStyle.Top };
    private readonly Segmented _tabs = new("Arbeitsplätze", "Aktivität");
    private readonly InputBox _search = new();
    private readonly Panel _content = new() { Dock = DockStyle.Fill };
    private readonly CardList _cards = new();
    private readonly Panel _empty = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly CardList _activity = new() { Visible = false };
    private readonly NotifyIcon _tray = new();
    private readonly ContextMenuStrip _trayMenu = new();
    private readonly ToolStripMenuItem _trayStart = new("Arbeitsplatz starten");
    private readonly ToolStripMenuItem _trayUpdate = new("Nach Updates suchen …");
    private readonly Icon _icon = Ui.AppIcon();
    private readonly UpdateChecker _updateChecker;
    private UpdateInfo? _available;
    private Version? _dismissedVersion;
    private DateTime _lastUpdateCheck = DateTime.MinValue;
    private bool _checkingUpdates, _updating, _exiting;
    private readonly Dictionary<int, Guid> _hotkeyIds = new();
    private RunForm? _running;

    public string[] StartArgs { get; init; } = [];
    public HashSet<Guid> HotkeyFailures { get; } = new();

    public MainForm(Store store, ActivityLog log, string? dataDirArg, string? updateSource = null)
    {
        _store = store;
        _log = log;
        _dataDirArg = dataDirArg;
        _updateChecker = new UpdateChecker(releaseUrl: updateSource);
        Text = "Fokusplatz";
        Icon = _icon;
        Font = Ui.Base;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(Ui.S(760), Ui.S(520));
        Size = new Size(Ui.S(1040), Ui.S(720));
        KeyPreview = true;

        BuildHeader();
        BuildBanner();
        BuildTabs();
        BuildEmpty();
        _content.Controls.AddRange([_cards, _activity, _empty]);
        _content.Padding = new Padding(Ui.S(24), Ui.S(8), Ui.S(24), Ui.S(16));
        Controls.Add(_content);
        Controls.Add(_tabBar);
        Controls.Add(_banner);
        Controls.Add(_header);
        BuildTray();

        Theme.Changed += ApplyTheme;
        _store.Changed += () => UiInvoke(() => { RebuildCards(); RegisterHotkeys(); RebuildTrayMenu(); });
        ApplyTheme();
        RebuildCards();
        RebuildActivity();
        RebuildTrayMenu();
        Shown += async (_, _) =>
        {
            if (_store.Data.Settings.CheckForUpdates) await CheckUpdatesQuietly();
        };
        HandleCreated += (_, _) => RegisterHotkeys();
    }

    private void UiInvoke(Action a)
    {
        if (IsDisposed) return;
        if (InvokeRequired) BeginInvoke(a); else a();
    }

    private void BuildHeader()
    {
        _header.Height = Ui.S(84);
        _subtitle.Text = Greeting();
        _new.Click += (_, _) => NewWorkspace();
        _settings.Click += (_, _) => OpenSettings();
        _update.Click += (_, _) => OpenUpdate();
        _header.Controls.AddRange([_title, _subtitle, _new, _settings, _update]);
        _header.Layout += (_, _) =>
        {
            _title.Location = new Point(Ui.S(24), Ui.S(14));
            _subtitle.Location = new Point(Ui.S(26), _title.Bottom + Ui.S(2));
            int x = _header.Width - Ui.S(24);
            foreach (var b in new[] { _new, _settings, _update })
            {
                x -= b.Width;
                b.Location = new Point(x, (_header.Height - b.Height) / 2);
                x -= Ui.S(8);
            }
        };
        _header.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.P.Border);
            e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
        };
    }

    private string Greeting()
    {
        var name = _store.Data.Settings.UserName;
        var g = Texts.Greeting(DateTime.Now) + (string.IsNullOrWhiteSpace(name) ? "" : ", " + name.Trim());
        int n = _store.Data.Workspaces.Count;
        return g + " · " + (n == 0 ? "Lege deinen ersten Arbeitsplatz an." : n == 1 ? "1 Arbeitsplatz gespeichert" : $"{n} Arbeitsplätze gespeichert");
    }

    private void BuildBanner()
    {
        _banner.Height = Ui.S(52);
        _banner.Controls.AddRange([_bannerText, _bannerInstall, _bannerLater]);
        _bannerInstall.Click += (_, _) => OpenUpdate();
        _bannerLater.Click += (_, _) => { _dismissedVersion = _available?.Version; _banner.Visible = false; };
        _banner.Layout += (_, _) =>
        {
            _bannerText.Location = new Point(Ui.S(24), (_banner.Height - _bannerText.Height) / 2);
            _bannerLater.Location = new Point(_banner.Width - Ui.S(24) - _bannerLater.Width, (_banner.Height - _bannerLater.Height) / 2);
            _bannerInstall.Location = new Point(_bannerLater.Left - Ui.S(8) - _bannerInstall.Width, _bannerLater.Top);
        };
    }

    private void BuildTabs()
    {
        _tabBar.Height = Ui.S(64);
        _tabs.Size = new Size(Ui.S(280), Ui.S(36));
        _search.Size = new Size(Ui.S(240), Ui.S(36));
        _search.Box.PlaceholderText = "Suchen …";
        _search.Box.TextChanged += (_, _) => RebuildCards();
        _tabs.SelectedIndexChanged += (_, _) => ShowPage();
        _tabBar.Controls.AddRange([_tabs, _search]);
        _tabBar.Layout += (_, _) =>
        {
            _tabs.Location = new Point(Ui.S(24), Ui.S(18));
            _search.Location = new Point(_tabBar.Width - Ui.S(24) - _search.Width, Ui.S(18));
        };
    }

    private void BuildEmpty()
    {
        var icon = new Label { Text = "\uE8A9", Font = Ui.IconFont(36f), AutoSize = true, Tag = "muted" };
        var title = Make.Label("Noch kein Arbeitsplatz", Ui.CardTitle);
        var text = Make.Label("Ein Arbeitsplatz merkt sich Programme, Dateien, Ordner, Webseiten und wo ihre Fenster liegen.\nMit einem Klick ist danach alles wieder da.", Ui.Base, muted: true);
        text.TextAlign = ContentAlignment.MiddleCenter;
        var fromOpen = new FlatButton("Aus offenen Fenstern erstellen", ButtonKind.Primary);
        var blank = new FlatButton("Leer beginnen");
        var import = new FlatButton("Importieren …", ButtonKind.Ghost);
        fromOpen.Click += (_, _) => NewWorkspace(fromOpenWindows: true);
        blank.Click += (_, _) => NewWorkspace();
        import.Click += (_, _) => ImportFromFile();
        _empty.Controls.AddRange([icon, title, text, fromOpen, blank, import]);
        _empty.Layout += (_, _) =>
        {
            int cx = _empty.Width / 2, y = Math.Max(Ui.S(20), _empty.Height / 2 - Ui.S(150));
            icon.Location = new Point(cx - icon.Width / 2, y);
            title.Location = new Point(cx - title.Width / 2, icon.Bottom + Ui.S(12));
            text.Location = new Point(cx - text.Width / 2, title.Bottom + Ui.S(8));
            int total = fromOpen.Width + blank.Width + import.Width + Ui.S(16);
            int x = cx - total / 2, by = text.Bottom + Ui.S(24);
            fromOpen.Location = new Point(x, by);
            blank.Location = new Point(fromOpen.Right + Ui.S(8), by);
            import.Location = new Point(blank.Right + Ui.S(8), by);
        };
    }

    private void ShowPage()
    {
        bool ws = _tabs.SelectedIndex == 0;
        _search.Visible = ws;
        _activity.Visible = !ws;
        if (ws) RebuildCards(); else { _cards.Visible = _empty.Visible = false; RebuildActivity(); }
    }

    private void RebuildCards()
    {
        _subtitle.Text = Greeting();
        if (_tabs.SelectedIndex != 0) return;
        var q = _search.Text.Trim();
        var list = _store.Data.Workspaces.Where(w => q.Length == 0
            || w.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || w.Description.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || w.Items.Any(i => i.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase))).ToList();
        _cards.SuspendLayout();
        foreach (Control c in _cards.Controls.Cast<Control>().ToList()) { _cards.Controls.Remove(c); c.Dispose(); }
        foreach (var ws in list)
        {
            var card = new WorkspaceCard(ws, HotkeyFailures.Contains(ws.Id));
            card.StartClicked += () => StartWorkspace(ws, preview: _store.Data.Settings.ShowPreview);
            card.EditClicked += () => EditWorkspace(ws);
            card.MenuClicked += p => ShowCardMenu(ws, card, p);
            _cards.Controls.Add(card);
        }
        if (list.Count == 0 && q.Length > 0)
        {
            var l = Make.Label($"Nichts gefunden für „{q}“.", Ui.Base, muted: true);
            l.Height = Ui.S(40);
            _cards.Controls.Add(l);
        }
        _cards.ResumeLayout();
        _empty.Visible = _store.Data.Workspaces.Count == 0;
        _cards.Visible = !_empty.Visible;
        _search.Visible = !_empty.Visible;
        Theme.Apply(_cards);
        _cards.PerformLayout();
    }

    private void RebuildActivity()
    {
        foreach (Control c in _activity.Controls.Cast<Control>().ToList()) { _activity.Controls.Remove(c); c.Dispose(); }
        if (_log.Runs.Count == 0)
        {
            var l = Make.Label("Hier erscheint, was beim Starten deiner Arbeitsplätze passiert ist.", Ui.Base, muted: true);
            l.Height = Ui.S(40);
            _activity.Controls.Add(l);
        }
        foreach (var r in _log.Runs) _activity.Controls.Add(new RunCard(r));
        if (_log.Runs.Count > 0)
        {
            var clear = new FlatButton("Verlauf leeren", ButtonKind.Ghost);
            clear.Click += (_, _) => { _log.Clear(); RebuildActivity(); };
            _activity.Controls.Add(clear);
        }
        Theme.Apply(_activity);
        _activity.PerformLayout();
    }

    private void ShowCardMenu(Workspace ws, Control card, Point p)
    {
        var m = new ContextMenuStrip { Font = Ui.Base };
        m.Items.Add("Starten", null, (_, _) => StartWorkspace(ws, preview: false));
        m.Items.Add("Vorschau vor dem Start …", null, (_, _) => StartWorkspace(ws, preview: true));
        m.Items.Add("Bearbeiten …", null, (_, _) => EditWorkspace(ws));
        m.Items.Add("Fensterpositionen jetzt übernehmen", null, (_, _) => CaptureNow(ws));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Duplizieren", null, (_, _) => { var copy = _store.Duplicate(ws); _store.Save(); EditWorkspace(copy); });
        m.Items.Add("Exportieren …", null, (_, _) => ExportToFile([ws], ws.Name));
        m.Items.Add("Desktop-Verknüpfung erstellen", null, (_, _) => CreateShortcut(ws));
        int idx = _store.Data.Workspaces.IndexOf(ws);
        if (idx > 0) m.Items.Add("Nach oben", null, (_, _) => { _store.Move(ws, -1); _store.Save(); });
        if (idx < _store.Data.Workspaces.Count - 1) m.Items.Add("Nach unten", null, (_, _) => { _store.Move(ws, 1); _store.Save(); });
        m.Items.Add(new ToolStripSeparator());
        var del = m.Items.Add("Löschen …", null, (_, _) => DeleteWorkspace(ws));
        del.ForeColor = Theme.P.Danger;
        StyleMenu(m);
        del.ForeColor = Theme.P.Danger;
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(card, p);
    }

    private void NewWorkspace(bool fromOpenWindows = false)
    {
        var ws = new Workspace
        {
            Name = _store.UniqueName("Neuer Arbeitsplatz"),
            Color = WorkspaceColors.All[_store.Data.Workspaces.Count % WorkspaceColors.All.Length],
            Symbol = WorkspaceSymbols.All[_store.Data.Workspaces.Count % WorkspaceSymbols.All.Length].Glyph,
        };
        if (fromOpenWindows)
        {
            using var pick = new WindowPickerDialog();
            if (pick.ShowDialog(this) != DialogResult.OK) return;
            ws.Items.AddRange(pick.Result);
        }
        using var f = new EditorForm(_store, ws, isNew: true, HotkeyInUse);
        if (f.ShowDialog(this) == DialogResult.OK)
        {
            _store.Add(f.Result);
            _store.Save();
        }
    }

    private void EditWorkspace(Workspace ws)
    {
        using var f = new EditorForm(_store, ws.Clone(), isNew: false, HotkeyInUse);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        int i = _store.Data.Workspaces.IndexOf(ws);
        if (i < 0) return;
        _store.Data.Workspaces[i] = f.Result;
        _store.Save();
    }

    private string? HotkeyInUse(string hotkey, Guid except) =>
        _store.Data.Workspaces.FirstOrDefault(w => w.Id != except && string.Equals(Hotkeys.Normalize(w.Hotkey), Hotkeys.Normalize(hotkey), StringComparison.OrdinalIgnoreCase))?.Name;

    private void DeleteWorkspace(Workspace ws)
    {
        if (MessageBox.Show(this, $"„{ws.Name}“ wirklich löschen?\n\nDeine Programme und Dateien bleiben unverändert – nur der gespeicherte Arbeitsplatz wird entfernt.",
                "Arbeitsplatz löschen", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        _store.Remove(ws);
        _store.Save();
    }

    private void CaptureNow(Workspace ws)
    {
        var copy = ws.Clone();
        int n = WindowCapture.CaptureOpen(copy, out var missing);
        if (n == 0)
        {
            MessageBox.Show(this, "Es wurde kein passendes offenes Fenster gefunden. Starte den Arbeitsplatz zuerst und ordne die Fenster so an, wie du sie haben möchtest.",
                "Fensterpositionen", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        copy.ArrangeWindows = true;
        int i = _store.Data.Workspaces.IndexOf(ws);
        if (i < 0) return;
        _store.Data.Workspaces[i] = copy;
        _store.Save();
        var msg = n == 1 ? "1 Fensterposition übernommen." : $"{n} Fensterpositionen übernommen.";
        if (missing.Count > 0) msg += "\n\nNicht offen: " + string.Join(", ", missing);
        MessageBox.Show(this, msg, "Fensterpositionen", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    public void StartByName(string name)
    {
        var ws = _store.FindByName(name.Trim());
        if (ws == null)
        {
            ShowWindow();
            MessageBox.Show(this, $"Es gibt keinen Arbeitsplatz „{name}“.", "Fokusplatz", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        StartWorkspace(ws, preview: false);
    }

    public void StartWorkspace(Workspace ws, bool preview)
    {
        if (_running is { IsDisposed: false })
        {
            _running.Activate();
            return;
        }
        if (ws.Items.Count(i => i.Enabled) == 0)
        {
            ShowWindow();
            if (MessageBox.Show(this, $"„{ws.Name}“ enthält noch keine Elemente. Jetzt bearbeiten?", "Fokusplatz", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                EditWorkspace(ws);
            return;
        }
        _running = new RunForm(_store, _log, ws, preview);
        _running.Finished += r =>
        {
            RebuildActivity();
            if (r.Problems > 0 && !Visible)
                _tray.ShowBalloonTip(6000, ws.Name, r.Summary, ToolTipIcon.Warning);
        };
        _running.FormClosed += (_, _) => _running = null;
        _running.Show();
        if (!preview && Visible && WindowState != FormWindowState.Minimized) WindowState = FormWindowState.Minimized;
        _running.Activate();
    }

    private void CreateShortcut(Workspace ws)
    {
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var safe = string.Concat(ws.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
            var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host fehlt.");
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic lnk = shell.CreateShortcut(Path.Combine(desktop, $"{safe} (Fokusplatz).lnk"));
            lnk.TargetPath = Updater.ExePath;
            lnk.Arguments = $"--starten \"{ws.Name}\"" + (_dataDirArg != null ? $" --daten \"{_dataDirArg}\"" : "");
            lnk.IconLocation = Updater.ExePath + ",0";
            lnk.Description = "Startet den Arbeitsplatz " + ws.Name;
            lnk.Save();
            MessageBox.Show(this, $"Auf dem Desktop liegt jetzt „{safe} (Fokusplatz)“. Ein Doppelklick startet den Arbeitsplatz direkt.", "Verknüpfung erstellt", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception e)
        {
            MessageBox.Show(this, "Die Verknüpfung konnte nicht erstellt werden:\n" + e.Message, "Fokusplatz", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public void ExportToFile(IEnumerable<Workspace> list, string name)
    {
        using var d = new SaveFileDialog
        {
            Title = "Arbeitsplätze exportieren",
            Filter = "Fokusplatz-Export (*.json)|*.json",
            FileName = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".fokusplatz.json",
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            File.WriteAllText(d.FileName, Store.Export(list));
            MessageBox.Show(this, "Export gespeichert. Die Datei enthält nur Namen, Pfade, Webadressen und Fensterpositionen – keine Inhalte deiner Dateien.",
                "Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception e)
        {
            MessageBox.Show(this, "Export fehlgeschlagen:\n" + e.Message, "Export", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public void ImportFromFile()
    {
        using var d = new OpenFileDialog { Title = "Arbeitsplätze importieren", Filter = "Fokusplatz-Export (*.json)|*.json|Alle Dateien (*.*)|*.*" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var list = Store.ParseImport(File.ReadAllText(d.FileName));
            bool replace = false;
            if (_store.Data.Workspaces.Count > 0)
            {
                var a = MessageBox.Show(this, $"{list.Count} Arbeitsplatz/-plätze gefunden.\n\nJa = zu den vorhandenen hinzufügen\nNein = vorhandene ersetzen",
                    "Importieren", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (a == DialogResult.Cancel) return;
                replace = a == DialogResult.No;
            }
            var added = _store.Import(list, replace);
            _store.Save();
            int missing = added.Sum(w => w.Items.Count(i => Launching.Check(i) != null));
            var msg = added.Count == 1 ? "1 Arbeitsplatz importiert." : $"{added.Count} Arbeitsplätze importiert.";
            if (missing > 0) msg += $"\n\n{missing} Element(e) wurden auf diesem PC nicht gefunden. Sie sind in der Übersicht markiert und lassen sich beim Bearbeiten neu zuordnen.";
            MessageBox.Show(this, msg, "Importieren", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception e)
        {
            MessageBox.Show(this, "Die Datei konnte nicht importiert werden:\n" + e.Message, "Importieren", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OpenSettings()
    {
        using var f = new SettingsForm(_store, _dataDirArg, this);
        if (f.ShowDialog(this) == DialogResult.OK)
        {
            Theme.Set(_store.Data.Settings.Theme);
            RebuildCards();
        }
    }

    // ---------- Hotkeys ----------

    private void RegisterHotkeys()
    {
        if (!IsHandleCreated) return;
        foreach (var id in _hotkeyIds.Keys) Native.UnregisterHotKey(Handle, id);
        _hotkeyIds.Clear();
        HotkeyFailures.Clear();
        int next = 1;
        foreach (var ws in _store.Data.Workspaces)
        {
            var hk = Hotkeys.Parse(ws.Hotkey);
            if (hk == null) continue;
            uint mods = Native.MOD_NOREPEAT;
            if (hk.Value.Mods.HasFlag(HotkeyMods.Alt)) mods |= 1;
            if (hk.Value.Mods.HasFlag(HotkeyMods.Strg)) mods |= 2;
            if (hk.Value.Mods.HasFlag(HotkeyMods.Umschalt)) mods |= 4;
            if (hk.Value.Mods.HasFlag(HotkeyMods.Win)) mods |= 8;
            int id = next++;
            if (Native.RegisterHotKey(Handle, id, mods, (uint)hk.Value.VirtualKey)) _hotkeyIds[id] = ws.Id;
            else HotkeyFailures.Add(ws.Id);
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY && _hotkeyIds.TryGetValue(m.WParam.ToInt32(), out var id))
        {
            var ws = _store.Find(id);
            if (ws != null) BeginInvoke(() => StartWorkspace(ws, preview: false));
        }
        base.WndProc(ref m);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.N: NewWorkspace(); return true;
            case Keys.Control | Keys.F: _tabs.SelectedIndex = 0; _search.Box.Focus(); return true;
            case Keys.Control | Keys.Oemcomma: OpenSettings(); return true;
            case Keys.F5: RebuildCards(); return true;
        }
        if (keyData >= (Keys.Control | Keys.D1) && keyData <= (Keys.Control | Keys.D9))
        {
            int i = (int)(keyData & Keys.KeyCode) - (int)Keys.D1;
            if (i < _store.Data.Workspaces.Count) { StartWorkspace(_store.Data.Workspaces[i], _store.Data.Settings.ShowPreview); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---------- Tray ----------

    private void BuildTray()
    {
        var open = new ToolStripMenuItem("Öffnen", null, (_, _) => ShowWindow()) { Font = new Font(Ui.Base, FontStyle.Bold) };
        var create = new ToolStripMenuItem("Neuer Arbeitsplatz …", null, (_, _) => { ShowWindow(); NewWorkspace(); });
        var exit = new ToolStripMenuItem("Beenden", null, (_, _) => ExitApp());
        _trayUpdate.Click += (_, _) => { ShowWindow(); OpenUpdate(); };
        _trayMenu.Items.AddRange([open, _trayStart, create, _trayUpdate, new ToolStripSeparator(), exit]);
        _trayMenu.Font = Ui.Base;
        _tray.ContextMenuStrip = _trayMenu;
        _tray.Icon = _icon;
        _tray.Text = "Fokusplatz";
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => ShowWindow();
        _tray.BalloonTipClicked += (_, _) => ShowWindow();
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
    }

    private void RebuildTrayMenu()
    {
        _trayStart.DropDownItems.Clear();
        foreach (var ws in _store.Data.Workspaces)
        {
            var w = ws;
            var item = new ToolStripMenuItem(w.Name.Replace("&", "&&"), null, (_, _) => StartWorkspace(w, preview: false));
            if (!string.IsNullOrEmpty(w.Hotkey)) item.ShortcutKeyDisplayString = w.Hotkey;
            _trayStart.DropDownItems.Add(item);
        }
        _trayStart.Enabled = _store.Data.Workspaces.Count > 0;
        StyleMenu(_trayMenu);
        foreach (ToolStripItem i in _trayStart.DropDownItems) i.ForeColor = Theme.P.Text;
        if (_trayStart.DropDown is ToolStripDropDownMenu dd) dd.Renderer = _trayMenu.Renderer;
    }

    public void ShowWindow()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
        RebuildCards();
        if (_store.Data.Settings.CheckForUpdates && DateTime.Now - _lastUpdateCheck > TimeSpan.FromMinutes(30))
            _ = CheckUpdatesQuietly();
    }

    private void ExitApp()
    {
        _exiting = true;
        _tray.Visible = false;
        Close();
        Application.Exit();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing && _store.Data.Settings.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            if (!_store.Data.Settings.TrayHintShown)
            {
                _store.Data.Settings.TrayHintShown = true;
                _store.Save();
                _tray.ShowBalloonTip(5000, "Fokusplatz ist weiter da",
                    "Über das Symbol neben der Uhr startest du deine Arbeitsplätze. Tastenkürzel funktionieren weiter.", ToolTipIcon.Info);
            }
            return;
        }
        _tray.Visible = false;
        base.OnFormClosing(e);
        if (!e.Cancel) Application.Exit();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyTitleBar(this);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && IsHandleCreated) Theme.ApplyTitleBar(this);
    }

    private void ApplyTheme()
    {
        Theme.Apply(this);
        _header.BackColor = Theme.P.Surface;
        _tabBar.BackColor = Theme.P.Back;
        _banner.BackColor = Ui.Blend(Theme.P.Back, Theme.P.Accent, Theme.P.Dark ? 0.22f : 0.10f);
        _content.BackColor = Theme.P.Back;
        StyleMenu(_trayMenu);
        Invalidate(true);
    }

    public static void StyleMenu(ToolStrip menu)
    {
        menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors()) { RoundedEdges = false };
        menu.BackColor = Theme.P.Surface;
        menu.ForeColor = Theme.P.Text;
        foreach (ToolStripItem i in menu.Items) i.ForeColor = Theme.P.Text;
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.P.Surface;
        public override Color ImageMarginGradientBegin => Theme.P.Surface;
        public override Color ImageMarginGradientMiddle => Theme.P.Surface;
        public override Color ImageMarginGradientEnd => Theme.P.Surface;
        public override Color MenuBorder => Theme.P.Border;
        public override Color MenuItemBorder => Theme.P.Selection;
        public override Color MenuItemSelected => Theme.P.Selection;
        public override Color SeparatorDark => Theme.P.Border;
        public override Color SeparatorLight => Theme.P.Surface;
    }

    // ---------- Updates ----------

    private async Task CheckUpdatesQuietly()
    {
        if (_checkingUpdates || _updating) return;
        _checkingUpdates = true;
        _lastUpdateCheck = DateTime.Now;
        UpdateInfo? info;
        try { info = await _updateChecker.GetLatestAsync(); }
        catch (Exception e) when (e is UpdateException or OperationCanceledException or HttpRequestException) { return; }
        finally { _checkingUpdates = false; }
        if (info == null || !info.IsNewerThan(Updater.CurrentVersion) || IsDisposed) return;
        SetAvailable(info);
    }

    private void SetAvailable(UpdateInfo? info)
    {
        _available = info != null && info.IsNewerThan(Updater.CurrentVersion) ? info : null;
        _update.Text = _available == null ? "Updates" : $"Update {_available.Version.ToString(3)}";
        _update.Kind = _available == null ? ButtonKind.Ghost : ButtonKind.Primary;
        _update.FitWidth();
        _update.Invalidate();
        if (_available != null)
            _bannerText.Text = $"Neue Version {_available.Version.ToString(3)} verfügbar  ·  Installiert: {Updater.CurrentVersion.ToString(3)}";
        _banner.Visible = _available != null && _available.Version != _dismissedVersion;
        _banner.PerformLayout();
        _trayUpdate.Text = _available == null ? "Nach Updates suchen …" : $"Update {_available.Version.ToString(3)} installieren …";
        _header.PerformLayout();
    }

    private void OpenUpdate()
    {
        if (_updating) return;
        using var f = new UpdateForm(_updateChecker, _available);
        var result = f.ShowDialog(this);
        SetAvailable(f.Info);
        if (result == DialogResult.OK && f.Info != null) PerformUpdate();
    }

    private void PerformUpdate()
    {
        _updating = true;
        try
        {
            Updater.Swap();
            Updater.StartUpdated(StartArgs);
        }
        catch (Exception e)
        {
            try { Updater.Rollback(); } catch { }
            _updating = false;
            MessageBox.Show(this, "Das Update konnte nicht installiert werden:\n\n" + e.Message + "\n\nDie bisherige Version läuft unverändert weiter.",
                "Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        ExitApp();
    }

    public void ShowUpdatedHint() =>
        _tray.ShowBalloonTip(6000, "Fokusplatz wurde aktualisiert",
            $"Jetzt läuft Version {Updater.CurrentVersion.ToString(3)}. Deine Arbeitsplätze sind unverändert.", ToolTipIcon.Info);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (IsHandleCreated) foreach (var id in _hotkeyIds.Keys) Native.UnregisterHotKey(Handle, id);
            _tray.Dispose();
            Theme.Changed -= ApplyTheme;
        }
        base.Dispose(disposing);
    }
}

/// <summary>Vertical list of cards that fill the available width.</summary>
public sealed class CardList : Panel
{
    public CardList()
    {
        Dock = DockStyle.Fill;
        AutoScroll = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        int y = AutoScrollPosition.Y;
        int w = ClientSize.Width - Ui.S(2);
        foreach (Control c in Controls)
        {
            if (!c.Visible) continue;
            if (c is FlatButton) c.Location = new Point(0, y);
            else c.SetBounds(0, y, w, c.Height);
            y += c.Height + Ui.S(12);
        }
        AutoScrollMinSize = new Size(0, y - AutoScrollPosition.Y);
        base.OnLayout(levent);
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        PerformLayout();
    }
}
