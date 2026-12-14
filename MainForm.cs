using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RobloxGroupViewer;

sealed class MainForm : Form
{
    static readonly Color BgC = Color.FromArgb(22, 23, 26);
    static readonly Color SurfaceC = Color.FromArgb(30, 32, 36);
    static readonly Color CardC = Color.FromArgb(40, 43, 49);
    static readonly Color BorderC = Color.FromArgb(58, 62, 70);
    static readonly Color TextC = Color.FromArgb(236, 237, 240);
    static readonly Color MutedC = Color.FromArgb(150, 156, 168);
    static readonly Color AccentC = Color.FromArgb(59, 130, 246);
    static readonly Color GoodC = Color.FromArgb(52, 199, 110);
    static readonly Color BadC = Color.FromArgb(239, 83, 80);
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string[] TimeFrames = { "Day", "Week", "Month", "Year" };
    static readonly string[] TxTypes = { "Sale", "AffiliateSale", "GroupPayout", "Purchase", "PremiumPayout", "AdImpressionPayout", "DevEx" };
    static readonly string[] PageNames = { "Overview", "Revenue", "Games", "Game Passes", "Transactions" };
    static readonly HttpClient ImgHttp = new() { Timeout = TimeSpan.FromSeconds(20) };

    RobloxClient? _api;
    long _meId;
    List<GroupInfo> _groups = new();
    GroupInfo? _current;
    string _page = "Overview";
    int _loadGen;

    // header
    readonly TextBox txtCookie = new();
    readonly CheckBox chkShow = new(), chkRemember = new();
    readonly Button btnLoad = new(), btnForget = new();
    readonly Label lblStatus = new(), lblUser = new();
    // groups list
    readonly ListView lvGroups;
    readonly ImageList groupImages = new() { ImageSize = new Size(28, 28), ColorDepth = ColorDepth.Depth32Bit };
    readonly Label lblTotals = new();
    // tabs
    readonly Dictionary<string, Button> tabButtons = new();
    readonly Dictionary<string, Control> pages = new();
    readonly Button btnRefresh = new(), btnExport = new();
    // overview
    readonly PictureBox picGroup = new();
    readonly Label lblGroupName = new(), lblGroupMeta = new();
    readonly LinkLabel lnkGroup = new();
    readonly Dictionary<string, Label> cards = new();
    readonly TextBox txtDesc = new();
    readonly ListView lvPayouts;
    // other pages
    readonly ListView lvRevenue, lvGames, lvPasses, lvTx;
    readonly ImageList gameImages = new() { ImageSize = new Size(32, 32), ColorDepth = ColorDepth.Depth32Bit };
    readonly Label lblRevenueNote = new(), lblGamesNote = new(), lblPassesNote = new(), lblTxNote = new();
    readonly ComboBox cboTx = new();
    readonly Button btnTxMore = new();

    public MainForm()
    {
        lvGroups = MakeList(("Group", 190, false), ("Funds (R$)", 90, true), ("Members", 80, true));
        lvPayouts = MakeList(("Recipient", 320, false), ("Share", 120, true));
        lvRevenue = MakeList(("Category", 260, false), ("Day", 110, true), ("Week", 110, true), ("Month", 110, true), ("Year", 120, true));
        lvGames = MakeList(("Game", 240, false), ("Playing", 75, true), ("Visits", 100, true), ("Favorites", 85, true),
            ("Likes", 70, true), ("Dislikes", 70, true), ("Rating", 65, true), ("Max", 50, true), ("Genre", 90, false),
            ("Created", 90, false), ("Updated", 90, false), ("Universe ID", 100, false), ("Place ID", 110, false));
        lvPasses = MakeList(("Pass", 240, false), ("Game", 220, false), ("Price (R$)", 90, true), ("For sale", 70, false), ("Pass ID", 110, false));
        lvTx = MakeList(("Date", 130, false), ("Item", 220, false), ("Item type", 90, false), ("Place", 170, false),
            ("From / To", 150, false), ("Amount (R$)", 95, true), ("Status", 70, false));

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Roblox Group Viewer";
        Font = new Font("Segoe UI", 9.5f);
        BackColor = BgC;
        ForeColor = TextC;
        Size = new Size(1320, 820);
        MinimumSize = new Size(1000, 640);
        StartPosition = FormStartPosition.CenterScreen;

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            BackColor = BorderC,
            SplitterWidth = 1,
            FixedPanel = FixedPanel.Panel1,
        };
        split.Panel1.Controls.Add(BuildGroupsPanel());
        split.Panel2.Controls.Add(BuildRightPanel());
        Controls.Add(split);
        Controls.Add(BuildHeader());
        ResumeLayout(false);
        PerformLayout();
        split.SplitterDistance = 390;

        lvGroups.SmallImageList = groupImages;
        lvGames.SmallImageList = gameImages;
        lvGroups.SelectedIndexChanged += async (_, _) =>
        {
            if (lvGroups.SelectedItems.Count == 0) return;
            var g = (GroupInfo)lvGroups.SelectedItems[0].Tag!;
            if (g == _current) return;
            _current = g;
            await OpenGroupAsync(g, force: false);
        };
        lvGroups.ItemActivate += (_, _) => { if (lvGroups.SelectedItems.Count > 0) OpenUrl($"https://www.roblox.com/communities/{((GroupInfo)lvGroups.SelectedItems[0].Tag!).Id}"); };
        lvGames.ItemActivate += (_, _) => { if (lvGames.SelectedItems.Count > 0 && lvGames.SelectedItems[0].Tag is GameRow x) OpenUrl($"https://www.roblox.com/games/{x.RootPlaceId}"); };
        lvPasses.ItemActivate += (_, _) => { if (lvPasses.SelectedItems.Count > 0 && lvPasses.SelectedItems[0].Tag is PassRow p) OpenUrl($"https://www.roblox.com/game-pass/{p.Id}"); };

        ShowPage("Overview");
        ClearAll();
        SetStatus("Paste your cookie and press Load. It is only sent to roblox.com over HTTPS, and this tool is read-only.", MutedC);

        Shown += async (_, _) =>
        {
            var saved = CookieStore.Load();
            if (saved != null)
            {
                txtCookie.Text = saved;
                chkRemember.Checked = true;
                await LoadAccountAsync();
            }
        };
    }

    // ================================================================ UI construction

    Control BuildHeader()
    {
        var t = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 88,
            ColumnCount = 6,
            RowCount = 2,
            Padding = new Padding(12, 10, 12, 4),
            BackColor = SurfaceC,
        };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 4; i++) t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var lbl = new Label { Text = ".ROBLOSECURITY", AutoSize = true, ForeColor = MutedC, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) };

        txtCookie.UseSystemPasswordChar = true;
        txtCookie.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        txtCookie.BackColor = CardC;
        txtCookie.ForeColor = TextC;
        txtCookie.BorderStyle = BorderStyle.FixedSingle;
        txtCookie.PlaceholderText = "Paste your .ROBLOSECURITY cookie value here";
        txtCookie.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            await LoadAccountAsync();
        };

        chkShow.Text = "Show";
        chkShow.AutoSize = true;
        chkShow.ForeColor = MutedC;
        chkShow.Anchor = AnchorStyles.Left;
        chkShow.Margin = new Padding(10, 0, 0, 0);
        chkShow.CheckedChanged += (_, _) => txtCookie.UseSystemPasswordChar = !chkShow.Checked;

        chkRemember.Text = "Remember (encrypted)";
        chkRemember.AutoSize = true;
        chkRemember.ForeColor = MutedC;
        chkRemember.Anchor = AnchorStyles.Left;
        chkRemember.Margin = new Padding(10, 0, 0, 0);
        chkRemember.CheckedChanged += (_, _) =>
        {
            if (!chkRemember.Checked) CookieStore.Delete();
            else if (_meId != 0) { var c = NormalizeCookie(txtCookie.Text); if (c.Length > 0) CookieStore.Save(c); }
        };

        StyleButton(btnLoad, "Load", primary: true);
        btnLoad.Click += async (_, _) => await LoadAccountAsync();
        StyleButton(btnForget, "Forget", primary: false);
        btnForget.Click += (_, _) => Forget();

        lblStatus.Dock = DockStyle.Fill;
        lblStatus.TextAlign = ContentAlignment.MiddleLeft;
        lblStatus.AutoEllipsis = true;
        lblUser.Dock = DockStyle.Fill;
        lblUser.TextAlign = ContentAlignment.MiddleRight;
        lblUser.ForeColor = TextC;
        lblUser.AutoEllipsis = true;

        t.Controls.Add(lbl, 0, 0);
        t.Controls.Add(txtCookie, 1, 0);
        t.Controls.Add(chkShow, 2, 0);
        t.Controls.Add(chkRemember, 3, 0);
        t.Controls.Add(btnLoad, 4, 0);
        t.Controls.Add(btnForget, 5, 0);
        t.Controls.Add(lblStatus, 0, 1);
        t.SetColumnSpan(lblStatus, 2);
        t.Controls.Add(lblUser, 2, 1);
        t.SetColumnSpan(lblUser, 4);
        return t;
    }

    Control BuildGroupsPanel()
    {
        var p = new Panel { Dock = DockStyle.Fill, BackColor = SurfaceC, Padding = new Padding(10, 6, 0, 6) };
        var title = Section("GROUPS YOU OWN");
        title.Dock = DockStyle.Top;
        lblTotals.Dock = DockStyle.Bottom;
        lblTotals.Height = 46;
        lblTotals.ForeColor = MutedC;
        lblTotals.TextAlign = ContentAlignment.MiddleLeft;
        lvGroups.Dock = DockStyle.Fill;
        p.Controls.Add(lvGroups);
        p.Controls.Add(title);
        p.Controls.Add(lblTotals);
        return p;
    }

    Control BuildRightPanel()
    {
        var p = new Panel { Dock = DockStyle.Fill, BackColor = BgC };

        var strip = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = BgC, Padding = new Padding(10, 8, 10, 2) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = BgC };
        foreach (var name in PageNames)
        {
            var b = new Button
            {
                Text = name, FlatStyle = FlatStyle.Flat, AutoSize = true, Padding = new Padding(8, 2, 8, 2),
                Margin = new Padding(0, 0, 4, 0), Cursor = Cursors.Hand, UseVisualStyleBackColor = false,
            };
            b.FlatAppearance.BorderSize = 0;
            b.Click += (_, _) => ShowPage(name);
            tabButtons[name] = b;
            flow.Controls.Add(b);
        }
        var right = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 230, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, BackColor = BgC };
        StyleButton(btnExport, "Export CSV", primary: false);
        StyleButton(btnRefresh, "Refresh", primary: false);
        btnExport.Click += (_, _) => ExportCsv();
        btnRefresh.Click += async (_, _) =>
        {
            if (_current != null) await OpenGroupAsync(_current, force: true);
            else await LoadAccountAsync();
        };
        right.Controls.Add(btnExport);
        right.Controls.Add(btnRefresh);
        strip.Controls.Add(flow);
        strip.Controls.Add(right);

        var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 12), BackColor = BgC };
        pages["Overview"] = BuildOverview();
        pages["Revenue"] = ListPage(lvRevenue, lblRevenueNote);
        pages["Games"] = ListPage(lvGames, lblGamesNote);
        pages["Game Passes"] = ListPage(lvPasses, lblPassesNote);
        pages["Transactions"] = BuildTxPage();
        foreach (var c in pages.Values) { c.Dock = DockStyle.Fill; c.Visible = false; content.Controls.Add(c); }

        p.Controls.Add(content);
        p.Controls.Add(strip);
        return p;
    }

    Control BuildOverview()
    {
        var p = new Panel { AutoScroll = true, BackColor = BgC };

        var head = new Panel { Height = 86, BackColor = BgC };
        picGroup.Size = new Size(64, 64);
        picGroup.Location = new Point(0, 8);
        picGroup.SizeMode = PictureBoxSizeMode.Zoom;
        picGroup.BackColor = CardC;
        lblGroupName.Location = new Point(78, 6);
        lblGroupName.AutoSize = true;
        lblGroupName.Font = new Font("Segoe UI", 16f, FontStyle.Bold);
        lblGroupName.ForeColor = TextC;
        lblGroupMeta.Location = new Point(80, 42);
        lblGroupMeta.AutoSize = true;
        lblGroupMeta.ForeColor = MutedC;
        lnkGroup.Location = new Point(80, 62);
        lnkGroup.AutoSize = true;
        lnkGroup.Text = "Open community page";
        lnkGroup.LinkColor = AccentC;
        lnkGroup.ActiveLinkColor = AccentC;
        lnkGroup.VisitedLinkColor = AccentC;
        lnkGroup.LinkClicked += (_, _) => { if (_current != null) OpenUrl($"https://www.roblox.com/communities/{_current.Id}"); };
        head.Controls.AddRange(new Control[] { picGroup, lblGroupName, lblGroupMeta, lnkGroup });

        var flow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 8, 0, 0), BackColor = BgC };
        foreach (var (key, title) in new[] {
            ("funds", "Group funds"), ("pending", "Pending Robux"), ("sales", "Item sales (30 days)"), ("members", "Members"),
            ("games", "Games"), ("playing", "Playing now"), ("visits", "Total visits"), ("favorites", "Favorites") })
        {
            flow.Controls.Add(Card(title, out var value));
            cards[key] = value;
        }

        txtDesc.Multiline = true;
        txtDesc.ReadOnly = true;
        txtDesc.ScrollBars = ScrollBars.Vertical;
        txtDesc.BackColor = CardC;
        txtDesc.ForeColor = TextC;
        txtDesc.BorderStyle = BorderStyle.None;
        txtDesc.Height = 120;
        lvPayouts.Height = 170;

        StackTop(p, head, flow, Section("DESCRIPTION & SHOUT"), txtDesc, Section("RECURRING PAYOUTS"), lvPayouts);
        return p;
    }

    Control BuildTxPage()
    {
        var p = new Panel { BackColor = BgC };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, WrapContents = false, BackColor = BgC };
        cboTx.DropDownStyle = ComboBoxStyle.DropDownList;
        cboTx.FlatStyle = FlatStyle.Flat;
        cboTx.BackColor = CardC;
        cboTx.ForeColor = TextC;
        cboTx.Width = 190;
        cboTx.Margin = new Padding(0, 4, 8, 0);
        cboTx.Items.AddRange(TxTypes);
        cboTx.SelectedIndex = 0;
        cboTx.SelectedIndexChanged += async (_, _) => { if (_current != null) await EnsureTxAsync(_current, CurrentTxType); };
        StyleButton(btnTxMore, "Load more", primary: false);
        btnTxMore.Margin = new Padding(0, 2, 12, 0);
        btnTxMore.Click += async (_, _) => { if (_current != null) await EnsureTxAsync(_current, CurrentTxType, more: true); };
        lblTxNote.AutoSize = true;
        lblTxNote.ForeColor = MutedC;
        lblTxNote.Margin = new Padding(0, 9, 0, 0);
        bar.Controls.Add(cboTx);
        bar.Controls.Add(btnTxMore);
        bar.Controls.Add(lblTxNote);
        lvTx.Dock = DockStyle.Fill;
        p.Controls.Add(lvTx);
        p.Controls.Add(bar);
        return p;
    }

    static Control ListPage(ListView lv, Label note)
    {
        var p = new Panel { BackColor = BgC };
        note.Dock = DockStyle.Top;
        note.Height = 30;
        note.ForeColor = MutedC;
        note.TextAlign = ContentAlignment.MiddleLeft;
        note.AutoEllipsis = true;
        lv.Dock = DockStyle.Fill;
        p.Controls.Add(lv);
        p.Controls.Add(note);
        return p;
    }

    static ListView MakeList(params (string name, int width, bool right)[] cols)
    {
        var lv = new ListView
        {
            View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = true,
            BorderStyle = BorderStyle.None, BackColor = SurfaceC, ForeColor = TextC,
        };
        foreach (var c in cols) lv.Columns.Add(c.name, c.width, c.right ? HorizontalAlignment.Right : HorizontalAlignment.Left);
        var sorter = new LvSorter();
        lv.ColumnClick += (_, e) =>
        {
            if (sorter.Col == e.Column) sorter.Asc = !sorter.Asc;
            else { sorter.Col = e.Column; sorter.Asc = e.Column == 0; }
            lv.ListViewItemSorter = sorter;
            lv.Sort();
        };
        lv.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.C && lv.SelectedItems.Count > 0)
            {
                var sb = new StringBuilder();
                foreach (ListViewItem it in lv.SelectedItems)
                    sb.AppendLine(string.Join("\t", it.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(s => s.Text)));
                Clipboard.SetText(sb.ToString());
            }
            else if (e.Control && e.KeyCode == Keys.A)
            {
                foreach (ListViewItem it in lv.Items) it.Selected = true;
            }
        };
        return lv;
    }

    static Panel Card(string title, out Label value)
    {
        var p = new Panel { Width = 196, Height = 72, BackColor = CardC, Margin = new Padding(0, 0, 10, 10) };
        var t = new Label { Text = title, ForeColor = MutedC, AutoSize = false, Location = new Point(12, 9), Size = new Size(180, 18), Font = new Font("Segoe UI", 8.5f) };
        value = new Label { Text = "—", ForeColor = TextC, Font = new Font("Segoe UI", 15f, FontStyle.Bold), Location = new Point(10, 29), Size = new Size(184, 34), AutoSize = false, AutoEllipsis = true };
        p.Controls.Add(t);
        p.Controls.Add(value);
        return p;
    }

    static Label Section(string text) => new()
    {
        Text = text, ForeColor = MutedC, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
        Height = 32, AutoSize = false, TextAlign = ContentAlignment.BottomLeft, Padding = new Padding(0, 0, 0, 4), UseMnemonic = false,
    };

    static void StackTop(Control parent, params Control[] items)
    {
        foreach (var c in items) { c.Dock = DockStyle.Top; parent.Controls.Add(c); }
        foreach (var c in items) c.BringToFront();
    }

    static void StyleButton(Button b, string text, bool primary)
    {
        b.Text = text;
        b.FlatStyle = FlatStyle.Flat;
        b.AutoSize = true;
        b.Padding = new Padding(10, 2, 10, 2);
        b.BackColor = primary ? AccentC : CardC;
        b.ForeColor = Color.White;
        b.FlatAppearance.BorderColor = primary ? AccentC : BorderC;
        b.Cursor = Cursors.Hand;
        b.Anchor = AnchorStyles.Left;
        b.Margin = new Padding(8, 0, 0, 0);
        b.UseVisualStyleBackColor = false;
    }

    void ShowPage(string name)
    {
        _page = name;
        foreach (var (k, b) in tabButtons)
        {
            bool active = k == name;
            b.BackColor = active ? CardC : BgC;
            b.ForeColor = active ? TextC : MutedC;
        }
        foreach (var (k, c) in pages) c.Visible = k == name;
        if (_current?.Data != null)
        {
            if (name == "Game Passes") _ = EnsurePassesAsync(_current);
            if (name == "Transactions") _ = EnsureTxAsync(_current, CurrentTxType);
        }
    }

    // ================================================================ Loading

    async Task LoadAccountAsync()
    {
        var cookie = NormalizeCookie(txtCookie.Text);
        if (cookie.Length == 0) { SetStatus("Paste your .ROBLOSECURITY cookie first.", BadC); return; }
        if (cookie.Any(char.IsControl) || cookie.Contains(' ')) { SetStatus("That cookie contains invalid characters.", BadC); return; }

        int gen = ++_loadGen;
        btnLoad.Enabled = false;
        _api?.Dispose();
        var api = _api = new RobloxClient(cookie);
        _meId = 0;
        ClearAll();
        lblUser.Text = "";
        SetStatus("Checking cookie…", MutedC);
        try
        {
            var me = await api.GetMeAsync();
            if (gen != _loadGen) return;
            _meId = me.Id;
            if (chkRemember.Checked) CookieStore.Save(cookie); else CookieStore.Delete();
            lblUser.Text = $"Signed in as {me.DisplayName} (@{me.Name}) · ID {me.Id}";
            var robuxTask = Try(() => api.GetUserRobuxAsync(me.Id));

            SetStatus("Finding groups you own…", MutedC);
            var roles = await api.GetGroupRolesAsync(me.Id);
            if (gen != _loadGen) return;
            _groups = roles
                .Select(r => (g: r.O("group"), role: r.O("role")))
                .Where(x =>
                {
                    var ownerId = x.g.O("owner").LN("userId");
                    return ownerId == me.Id || (ownerId == null && x.role.L("rank") == 255);
                })
                .Select(x => new GroupInfo { Id = x.g.L("id"), Name = x.g.S("name"), MemberCount = x.g.L("memberCount"), RoleName = x.role.S("name") })
                .Where(g => g.Id != 0)
                .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            PopulateGroups();

            var (rok, robux, _) = await robuxTask;
            if (gen != _loadGen) return;
            if (rok) lblUser.Text += $" · Your Robux: R$ {Fmt(robux)}";

            if (_groups.Count == 0) { SetStatus($"Signed in, but {me.Name} doesn't own any groups.", MutedC); return; }

            SetStatus($"Loading funds for {_groups.Count} group(s)…", MutedC);
            var iconTask = LoadGroupIconsAsync(api, _groups, gen);
            await Task.WhenAll(_groups.Select(async g =>
            {
                var (ok, v, err) = await Try(() => api.GetGroupFundsAsync(g.Id));
                if (gen != _loadGen) return;
                g.Funds = ok ? v : null;
                g.FundsError = err;
                UpdateGroupRow(g);
            }));
            await iconTask;
            if (gen != _loadGen) return;
            UpdateTotals();
            SetStatus($"Loaded {_groups.Count} owned group(s). Select one to see its details.", GoodC);
            if (lvGroups.Items.Count > 0 && lvGroups.SelectedItems.Count == 0) lvGroups.Items[0].Selected = true;
        }
        catch (Exception ex)
        {
            if (gen == _loadGen) SetStatus(ex is ApiException ? ex.Message : "Error: " + ex.Message, BadC);
        }
        finally
        {
            if (gen == _loadGen) btnLoad.Enabled = true;
        }
    }

    async Task LoadGroupIconsAsync(RobloxClient api, List<GroupInfo> groups, int gen)
    {
        var (ok, urls, _) = await Try(() => api.GetGroupIconsAsync(groups.Select(g => g.Id)));
        if (!ok) return;
        await Task.WhenAll(groups.Select(async g =>
        {
            if (!urls.TryGetValue(g.Id, out var url)) return;
            var img = await LoadImageAsync(url);
            if (img == null || gen != _loadGen) return;
            g.Icon = img;
            var key = "g" + g.Id;
            if (!groupImages.Images.ContainsKey(key)) groupImages.Images.Add(key, img);
            if (_current == g) picGroup.Image = img;
        }));
        lvGroups.Invalidate();
    }

    async Task OpenGroupAsync(GroupInfo g, bool force)
    {
        var api = _api;
        if (api == null) return;
        if (force) { g.LoadTask = null; g.Data = null; }

        lblGroupName.Text = g.Name;
        lblGroupMeta.Text = $"ID {g.Id} · loading…";
        picGroup.Image = g.Icon;
        SetStatus($"Loading {g.Name}…", MutedC);

        g.LoadTask ??= LoadGroupDataAsync(api, g);
        GroupData d;
        try { d = await g.LoadTask; }
        catch (Exception ex) { if (_current == g) SetStatus("Error: " + ex.Message, BadC); return; }
        g.Data = d;
        if (_current != g) return;
        RenderGroup(g);
        SetStatus($"{g.Name} loaded at {DateTime.Now:HH:mm:ss}.", GoodC);
        if (_page == "Game Passes") _ = EnsurePassesAsync(g);
        if (_page == "Transactions") _ = EnsureTxAsync(g, CurrentTxType);
    }

    async Task<GroupData> LoadGroupDataAsync(RobloxClient api, GroupInfo g)
    {
        var d = new GroupData();
        var tDet = Try(() => api.GetGroupDetailsAsync(g.Id));
        var tFunds = Try(() => api.GetGroupFundsAsync(g.Id));
        var tRev = TimeFrames.Select(tf => (tf, t: Try(() => api.GetRevenueSummaryAsync(g.Id, tf)))).ToList();
        var tGames = Try(() => api.GetGroupGamesAsync(g.Id));
        var tPay = Try(() => api.GetPayoutsAsync(g.Id));

        var det = await tDet;
        d.Details = det.value;
        d.DetailsError = det.err;

        var funds = await tFunds;
        if (funds.ok) { g.Funds = funds.value; g.FundsError = null; UpdateGroupRow(g); UpdateTotals(); }

        foreach (var (tf, t) in tRev)
        {
            var r = await t;
            if (r.ok) d.Revenue[tf] = r.value; else d.RevenueErrors[tf] = r.err ?? "unknown error";
        }

        var games = await tGames;
        if (games.ok) d.Games = games.value; else d.GamesError = games.err;

        var pay = await tPay;
        if (pay.ok) d.Payouts = pay.value; else d.PayoutsError = pay.err;

        await Task.WhenAll(d.Games.Where(x => x.IconUrl.Length > 0).Select(async x =>
        {
            var key = "u" + x.UniverseId;
            if (gameImages.Images.ContainsKey(key)) return;
            var img = await LoadImageAsync(x.IconUrl);
            if (img != null && !gameImages.Images.ContainsKey(key)) gameImages.Images.Add(key, img);
        }));
        return d;
    }

    async Task EnsurePassesAsync(GroupInfo g)
    {
        var d = g.Data;
        var api = _api;
        if (d == null || api == null || d.Passes != null) return;
        if (d.PassesTask == null)
        {
            d.PassesTask = LoadPassesAsync(api, d);
            RenderPasses(g);
        }
        await d.PassesTask;
        if (_current == g) RenderPasses(g);
    }

    static async Task LoadPassesAsync(RobloxClient api, GroupData d)
    {
        var results = await Task.WhenAll(d.Games.Select(async game => (game, r: await Try(() => api.GetGamePassesAsync(game.UniverseId)))));
        var rows = new List<PassRow>();
        int errors = 0;
        foreach (var (game, r) in results)
        {
            if (r.ok) rows.AddRange(r.value.Select(p => p with { Game = game.Name }));
            else errors++;
        }
        d.PassesError = errors > 0 ? $"{errors} game(s) could not be read." : null;
        d.Passes = rows;
    }

    string CurrentTxType => cboTx.SelectedItem as string ?? "Sale";

    async Task EnsureTxAsync(GroupInfo g, string type, bool more = false)
    {
        var d = g.Data;
        var api = _api;
        if (d == null || api == null) return;
        if (!d.Tx.TryGetValue(type, out var st)) d.Tx[type] = st = new TxState();

        if (st.Loading != null) { await st.Loading; if (_current == g) RenderTx(g); return; }
        if (st.Loaded && (!more || st.Next == null)) { RenderTx(g); return; }

        st.Loading = LoadTxPageAsync(api, g.Id, st, type);
        RenderTx(g);
        await st.Loading;
        st.Loading = null;
        if (_current == g) RenderTx(g);
    }

    static async Task LoadTxPageAsync(RobloxClient api, long groupId, TxState st, string type)
    {
        var r = await Try(() => api.GetTransactionsAsync(groupId, type, st.Next));
        if (r.ok) { st.Rows.AddRange(r.value.rows); st.Next = r.value.next; st.Error = null; }
        else st.Error = r.err;
        st.Loaded = true;
    }

    // ================================================================ Rendering

    void ClearAll()
    {
        _groups = new();
        _current = null;
        Fill(lvGroups, Array.Empty<ListViewItem>());
        lblTotals.Text = "";
        lblGroupName.Text = "Select a group";
        lblGroupMeta.Text = "";
        picGroup.Image = null;
        foreach (var c in cards.Values) c.Text = "—";
        txtDesc.Text = "";
        foreach (var lv in new[] { lvPayouts, lvRevenue, lvGames, lvPasses, lvTx }) Fill(lv, Array.Empty<ListViewItem>());
        foreach (var l in new[] { lblRevenueNote, lblGamesNote, lblPassesNote, lblTxNote }) l.Text = "";
        btnTxMore.Enabled = false;
    }

    void PopulateGroups()
    {
        Fill(lvGroups, _groups.Select(g => new ListViewItem(new[] { g.Name, "…", Fmt(g.MemberCount) }) { Tag = g, ImageKey = "g" + g.Id }));
        UpdateTotals();
    }

    void UpdateGroupRow(GroupInfo g)
    {
        var it = lvGroups.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Tag == g);
        if (it == null) return;
        it.SubItems[1].Text = g.Funds is long f ? Fmt(f) : g.FundsError != null ? "n/a" : "…";
        it.ToolTipText = g.FundsError ?? "";
    }

    void UpdateTotals()
    {
        long funds = _groups.Sum(g => g.Funds ?? 0);
        long members = _groups.Sum(g => g.MemberCount);
        lblTotals.Text = _groups.Count == 0 ? "" : $"{_groups.Count} owned group(s)\nTotal funds R$ {Fmt(funds)} · {Fmt(members)} members";
    }

    void RenderGroup(GroupInfo g)
    {
        var d = g.Data!;
        var det = d.Details;
        lblGroupName.Text = g.Name;
        var meta = new List<string> { $"ID {g.Id}", $"Your role: {g.RoleName}" };
        if (det.BN("publicEntryAllowed") is bool pe) meta.Add(pe ? "Anyone can join" : "Manual approval");
        if (det.BN("hasVerifiedBadge") == true) meta.Add("Verified");
        if (det.BN("isLocked") == true) meta.Add("LOCKED");
        lblGroupMeta.Text = string.Join(" · ", meta);
        picGroup.Image = g.Icon;

        long? pending = d.Revenue.Values.Select(r => r.LN("pendingRobux")).FirstOrDefault(v => v != null);
        long? sales30 = d.Revenue.TryGetValue("Month", out var month) ? month.LN("itemSaleRobux") : null;
        SetCard("funds", g.Funds is long f ? "R$ " + Fmt(f) : "n/a");
        SetCard("pending", pending is long p ? "R$ " + Fmt(p) : "—");
        SetCard("sales", sales30 is long s ? "R$ " + Fmt(s) : "—");
        SetCard("members", Fmt(det.LN("memberCount") ?? g.MemberCount));
        SetCard("games", d.GamesError != null ? "n/a" : Fmt(d.Games.Count));
        SetCard("playing", Fmt(d.Games.Sum(x => x.Playing)));
        SetCard("visits", Fmt(d.Games.Sum(x => x.Visits)));
        SetCard("favorites", Fmt(d.Games.Sum(x => x.Favorites)));

        var sb = new StringBuilder();
        var desc = det.S("description");
        sb.AppendLine(string.IsNullOrWhiteSpace(desc) ? "(no description)" : desc);
        var shout = det.O("shout");
        if (!string.IsNullOrWhiteSpace(shout.S("body")))
        {
            sb.AppendLine();
            sb.AppendLine($"── Shout by {shout.O("poster").S("username")} · {FmtDateTime(shout.S("updated"))} ──");
            sb.AppendLine(shout.S("body"));
        }
        if (d.DetailsError != null) sb.AppendLine("\nDetails unavailable: " + d.DetailsError);
        txtDesc.Text = sb.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");

        if (d.PayoutsError != null) Fill(lvPayouts, new[] { Row("Unavailable: " + d.PayoutsError, "") });
        else if (d.Payouts.Count == 0) Fill(lvPayouts, new[] { Row("(no recurring payouts configured)", "") });
        else Fill(lvPayouts, d.Payouts.Select(po =>
        {
            var u = po.O("user");
            var display = u.S("displayName");
            var uname = FirstNonEmpty(u.S("username"), u.S("name"));
            var who = display.Length > 0 && uname.Length > 0 && display != uname ? $"{display} (@{uname})" : FirstNonEmpty(uname, display, u.S("userId"));
            var pct = po.LN("percentage") ?? po.LN("value");
            return Row(who, pct is long v ? v + "%" : "?");
        }));

        RenderRevenue(d);
        RenderGames(d);
        RenderPasses(g);
        RenderTx(g);
    }

    void RenderRevenue(GroupData d)
    {
        var keys = new List<string>();
        foreach (var tf in TimeFrames)
            if (d.Revenue.TryGetValue(tf, out var o))
                foreach (var kv in o)
                    if (kv.Value is JsonValue && !keys.Contains(kv.Key)) keys.Add(kv.Key);

        Fill(lvRevenue, keys.Select(k => Row(new[] { Pretty(k) }.Concat(TimeFrames.Select(tf =>
            d.Revenue.TryGetValue(tf, out var o) ? (o.LN(k) is long v ? Fmt(v) : o.S(k)) : "n/a")).ToArray())));

        lblRevenueNote.Text = d.RevenueErrors.Count == 0
            ? "Revenue summary in Robux (same numbers as the group's Revenue page). Click a header to sort."
            : "Some periods unavailable: " + string.Join("; ", d.RevenueErrors.Select(kv => $"{kv.Key}: {kv.Value}"));
    }

    void RenderGames(GroupData d)
    {
        if (d.GamesError != null)
        {
            Fill(lvGames, Array.Empty<ListViewItem>());
            lblGamesNote.Text = "Games unavailable: " + d.GamesError;
            return;
        }
        Fill(lvGames, d.Games.OrderByDescending(x => x.Playing).ThenByDescending(x => x.Visits).Select(x =>
        {
            long votes = x.Up + x.Down;
            var it = Row(x.Name, Fmt(x.Playing), Fmt(x.Visits), Fmt(x.Favorites), Fmt(x.Up), Fmt(x.Down),
                votes > 0 ? (100.0 * x.Up / votes).ToString("0.0", Inv) + "%" : "—",
                x.MaxPlayers > 0 ? Fmt(x.MaxPlayers) : "—", x.Genre, FmtDate(x.Created), FmtDate(x.Updated),
                x.UniverseId.ToString(Inv), x.RootPlaceId.ToString(Inv));
            it.Tag = x;
            it.ImageKey = "u" + x.UniverseId;
            return it;
        }));
        lblGamesNote.Text = $"{d.Games.Count} game(s) · {Fmt(d.Games.Sum(x => x.Playing))} playing now · {Fmt(d.Games.Sum(x => x.Visits))} total visits. Double-click a game to open it.";
    }

    void RenderPasses(GroupInfo g)
    {
        var d = g.Data;
        if (d == null) return;
        if (d.Passes == null)
        {
            Fill(lvPasses, Array.Empty<ListViewItem>());
            lblPassesNote.Text = d.PassesTask != null ? $"Loading game passes for {d.Games.Count} game(s)…" : "Game passes load when you open this tab.";
            return;
        }
        Fill(lvPasses, d.Passes.Select(p =>
        {
            var it = Row(p.Name, p.Game, p.Price is long v ? Fmt(v) : "—", p.ForSale is bool b ? (b ? "Yes" : "No") : "?", p.Id.ToString(Inv));
            it.Tag = p;
            return it;
        }));
        lblPassesNote.Text = $"{d.Passes.Count} pass(es) across {d.Games.Count} game(s). " + (d.PassesError ?? "") + " Double-click to open.";
    }

    void RenderTx(GroupInfo g)
    {
        var d = g.Data;
        if (d == null || !d.Tx.TryGetValue(CurrentTxType, out var st))
        {
            Fill(lvTx, Array.Empty<ListViewItem>());
            lblTxNote.Text = "";
            btnTxMore.Enabled = false;
            return;
        }
        Fill(lvTx, st.Rows.Select(t =>
        {
            var det = t.O("details");
            return Row(FmtDateTime(t.S("created")), det.S("name"), det.S("type"), det.O("place").S("name"),
                t.O("agent").S("name"), t.O("currency").LN("amount") is long a ? Fmt(a) : "",
                t.BN("isPending") == true ? "Pending" : "");
        }));
        long total = st.Rows.Sum(t => t.O("currency").L("amount"));
        long pend = st.Rows.Where(t => t.BN("isPending") == true).Sum(t => t.O("currency").L("amount"));
        lblTxNote.Text = st.Loading != null ? "Loading…"
            : st.Error != null ? "Error: " + st.Error
            : $"{st.Rows.Count} transaction(s) · total R$ {Fmt(total)} (R$ {Fmt(pend)} pending)" + (st.Next != null ? " · more available" : "");
        btnTxMore.Enabled = st.Next != null && st.Loading == null;
    }

    void SetCard(string key, string text) { if (cards.TryGetValue(key, out var l)) l.Text = text; }

    void SetStatus(string text, Color color)
    {
        lblStatus.Text = text;
        lblStatus.ForeColor = color;
    }

    void Forget()
    {
        _loadGen++;
        CookieStore.Delete();
        txtCookie.Clear();
        chkRemember.Checked = false;
        _api?.Dispose();
        _api = null;
        _meId = 0;
        ClearAll();
        lblUser.Text = "";
        btnLoad.Enabled = true;
        SetStatus("Cookie cleared from the app and from saved storage.", MutedC);
    }

    void ExportCsv()
    {
        ListView? lv = _page switch
        {
            "Overview" => lvPayouts, "Revenue" => lvRevenue, "Games" => lvGames,
            "Game Passes" => lvPasses, "Transactions" => lvTx, _ => null,
        };
        if (lv == null || lv.Items.Count == 0) { SetStatus("Nothing to export on this tab.", MutedC); return; }

        var baseName = Regex.Replace(_current?.Name ?? "export", @"[^\w\- ]", "").Trim();
        using var dlg = new SaveFileDialog
        {
            Filter = "CSV file (*.csv)|*.csv",
            FileName = $"{(baseName.Length > 0 ? baseName : "group")} - {_page} - {DateTime.Now:yyyy-MM-dd}.csv",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", lv.Columns.Cast<ColumnHeader>().Select(c => Csv(c.Text))));
        foreach (ListViewItem it in lv.Items)
            sb.AppendLine(string.Join(",", it.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(s => Csv(s.Text))));
        File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
        SetStatus($"Exported {lv.Items.Count} row(s) to {dlg.FileName}", GoodC);
    }

    // ================================================================ Helpers

    static async Task<(bool ok, T value, string? err)> Try<T>(Func<Task<T>> f)
    {
        try { return (true, await f(), null); }
        catch (Exception ex) { return (false, default!, ex.Message); }
    }

    static async Task<Image?> LoadImageAsync(string url)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var bytes = await ImgHttp.GetByteArrayAsync(url);
            using var ms = new MemoryStream(bytes);
            using var img = Image.FromStream(ms);
            return new Bitmap(img);
        }
        catch { return null; }
    }

    static string NormalizeCookie(string s)
    {
        s = s.Trim().Trim('"', '\'').Trim();
        const string prefix = ".ROBLOSECURITY=";
        if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) s = s[prefix.Length..];
        return s.TrimEnd(';').Trim();
    }

    static void Fill(ListView lv, IEnumerable<ListViewItem> items)
    {
        lv.BeginUpdate();
        lv.ListViewItemSorter = null;
        lv.Items.Clear();
        lv.Items.AddRange(items.ToArray());
        lv.EndUpdate();
    }

    static ListViewItem Row(params string[] cells) => new(cells);

    static string Fmt(long v) => v.ToString("N0", Inv);

    static string FmtDate(string s) =>
        DateTimeOffset.TryParse(s, Inv, DateTimeStyles.AssumeUniversal, out var d) ? d.LocalDateTime.ToString("yyyy-MM-dd", Inv) : s;

    static string FmtDateTime(string s) =>
        DateTimeOffset.TryParse(s, Inv, DateTimeStyles.AssumeUniversal, out var d) ? d.LocalDateTime.ToString("yyyy-MM-dd HH:mm", Inv) : s;

    static string Pretty(string key)
    {
        var s = Regex.Replace(key, "([a-z0-9])([A-Z])", "$1 $2");
        return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;
    }

    static string FirstNonEmpty(params string[] s) => s.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "";

    static string Csv(string s)
    {
        if (s.Length > 0 && "=+@".Contains(s[0])) s = "'" + s; // stop spreadsheet formula injection
        return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    sealed class LvSorter : System.Collections.IComparer
    {
        public int Col = -1;
        public bool Asc = true;

        public int Compare(object? x, object? y)
        {
            string a = Cell(x), b = Cell(y);
            int r = TryNum(a, out var na) && TryNum(b, out var nb) ? na.CompareTo(nb) : string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase);
            return Asc ? r : -r;
        }

        string Cell(object? o) => o is ListViewItem it && Col >= 0 && Col < it.SubItems.Count ? it.SubItems[Col].Text : "";

        static bool TryNum(string s, out double d) =>
            double.TryParse(s.Replace("R$", "").Replace(",", "").Replace("%", "").Trim(), NumberStyles.Float, Inv, out d);
    }
}
