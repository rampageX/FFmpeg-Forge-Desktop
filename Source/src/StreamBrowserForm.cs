using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.2: online TV and radio for Forge Player: IPTV channel lists of the iptv-org project (publicly available
    /// streams, by country or category), web radios of the radio-browser.info community directory, or any
    /// M3U / M3U8 / PLS / ASX / XSPF playlist URL. FFmpeg Forge hosts nothing: the lists and streams come from their
    /// publishers, and a channel may be offline or limited to its country.
    public class StreamBrowserForm : Form
    {
        readonly Action<List<MediaItem>, bool> deliver;
        readonly FlatBtn tTv, tRadio, tUrl, bLoad, bAdd, bPlay, bClose;
        readonly Panel pTv, pRadio, pUrl;
        readonly ComboBox cTv, cCountry;
        readonly TextBox tName, tTag, tUrlBox, tFilter;
        readonly DarkList list;
        readonly Label status;
        List<MediaItem> all = new List<MediaItem>();
        List<MediaItem> shown = new List<MediaItem>();
        int mode;
        volatile int gen;

        static readonly string[][] Countries =
        {
            new[] { "fr", "France" }, new[] { "be", "Belgium" }, new[] { "ch", "Switzerland" }, new[] { "ca", "Canada" }, new[] { "lu", "Luxembourg" },
            new[] { "us", "United States" }, new[] { "uk", "United Kingdom" }, new[] { "ie", "Ireland" }, new[] { "de", "Germany" }, new[] { "at", "Austria" },
            new[] { "es", "Spain" }, new[] { "pt", "Portugal" }, new[] { "it", "Italy" }, new[] { "nl", "Netherlands" }, new[] { "se", "Sweden" },
            new[] { "no", "Norway" }, new[] { "dk", "Denmark" }, new[] { "fi", "Finland" }, new[] { "pl", "Poland" }, new[] { "cz", "Czechia" },
            new[] { "gr", "Greece" }, new[] { "ro", "Romania" }, new[] { "hu", "Hungary" }, new[] { "tr", "Turkey" }, new[] { "ua", "Ukraine" },
            new[] { "ma", "Morocco" }, new[] { "dz", "Algeria" }, new[] { "tn", "Tunisia" }, new[] { "sn", "Senegal" }, new[] { "ci", "Ivory Coast" },
            new[] { "cm", "Cameroon" }, new[] { "cd", "DR Congo" }, new[] { "eg", "Egypt" }, new[] { "ng", "Nigeria" }, new[] { "za", "South Africa" },
            new[] { "br", "Brazil" }, new[] { "mx", "Mexico" }, new[] { "ar", "Argentina" }, new[] { "co", "Colombia" }, new[] { "cl", "Chile" },
            new[] { "ht", "Haiti" }, new[] { "jp", "Japan" }, new[] { "kr", "South Korea" }, new[] { "cn", "China" }, new[] { "in", "India" },
            new[] { "id", "Indonesia" }, new[] { "ph", "Philippines" }, new[] { "vn", "Vietnam" }, new[] { "th", "Thailand" }, new[] { "au", "Australia" },
            new[] { "nz", "New Zealand" }, new[] { "sa", "Saudi Arabia" }, new[] { "ae", "United Arab Emirates" }, new[] { "qa", "Qatar" }, new[] { "lb", "Lebanon" },
            new[] { "il", "Israel" }, new[] { "ir", "Iran" }, new[] { "pk", "Pakistan" }, new[] { "ru", "Russia" },
        };
        static readonly string[] Categories = { "animation", "auto", "business", "classic", "comedy", "cooking", "culture", "documentary", "education", "entertainment",
                                                "family", "general", "kids", "legislative", "lifestyle", "movies", "music", "news", "outdoor", "relax", "religious",
                                                "science", "series", "shop", "sports", "travel", "weather" };

        public StreamBrowserForm(Action<List<MediaItem>, bool> deliver, int startMode = 0)
        {
            this.deliver = deliver;
            Text = "Online TV and radio - Forge Player";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            ClientSize = new Size(Theme.S(860), Theme.S(620)); MinimumSize = new Size(Theme.S(640), Theme.S(420));
            StartPosition = FormStartPosition.CenterParent;
            AppIcon.Apply(this);

            var top = new Panel { Dock = DockStyle.Top, Height = Theme.S(108), Padding = new Padding(Theme.S(14), Theme.S(12), Theme.S(14), Theme.S(4)), BackColor = Theme.Panel };
            var tabs = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(42), WrapContents = false };
            tTv = new FlatBtn("TV channels (iptv-org)") { Width = Theme.S(196), Height = Theme.S(34), Margin = new Padding(0, 0, Theme.S(8), 0) };
            tRadio = new FlatBtn("Web radio (radio-browser.info)") { Width = Theme.S(236), Height = Theme.S(34), Margin = new Padding(0, 0, Theme.S(8), 0) };
            tUrl = new FlatBtn("Playlist or stream URL") { Width = Theme.S(196), Height = Theme.S(34) };
            tabs.Controls.AddRange(new Control[] { tTv, tRadio, tUrl });
            var src = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, Theme.S(8), 0, 0) };
            bLoad = new FlatBtn("Load") { Primary = true, Dock = DockStyle.Right, Width = Theme.S(110) };
            Func<ComboBox> Cb = () => new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Theme.Card, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat };
            Func<string, TextBox> Tb = cue => new TextBox { BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };

            pTv = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, Theme.S(10), 0) };
            cTv = Cb(); cTv.Dock = DockStyle.Fill; cTv.DropDownWidth = Theme.S(360); cTv.MaxDropDownItems = 24;
            cTv.Items.Add("All channels (about 10,000, slow to load)");
            foreach (var c in Countries.OrderBy(x => x[1])) cTv.Items.Add("Country: " + c[1]);
            foreach (var c in Categories) cTv.Items.Add("Category: " + char.ToUpper(c[0]) + c.Substring(1));
            cTv.SelectedIndex = 1 + Countries.OrderBy(x => x[1]).ToList().FindIndex(x => x[0] == "fr");
            pTv.Controls.Add(cTv);

            pRadio = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, Theme.S(10), 0), Visible = false };
            var rt = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
            rt.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40)); rt.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30)); rt.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
            tName = Tb("name"); tName.Dock = DockStyle.Fill; tTag = Tb("genre"); tTag.Dock = DockStyle.Fill;
            cCountry = Cb(); cCountry.Dock = DockStyle.Fill; cCountry.Items.Add("Any country"); foreach (var c in Countries.OrderBy(x => x[1])) cCountry.Items.Add(c[1]); cCountry.SelectedIndex = 0;
            rt.Controls.Add(tName, 0, 0); rt.Controls.Add(cCountry, 1, 0); rt.Controls.Add(tTag, 2, 0);
            pRadio.Controls.Add(rt);
            var tips = new ToolTip(); tips.SetToolTip(tName, "Station name (part of it), or empty"); tips.SetToolTip(tTag, "Genre, e.g. jazz, rock, news, classical");

            pUrl = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, Theme.S(10), 0), Visible = false };
            tUrlBox = Tb("url"); tUrlBox.Dock = DockStyle.Fill; tUrlBox.Text = "https://";
            pUrl.Controls.Add(tUrlBox);
            tips.SetToolTip(tUrlBox, "A playlist (M3U, M3U8, PLS, ASX, XSPF) or a stream: HTTP(S), HLS .m3u8, RTSP, RTMP, UDP / RTP, SRT");
            src.Controls.Add(pTv); src.Controls.Add(pRadio); src.Controls.Add(pUrl); src.Controls.Add(bLoad);
            top.Controls.Add(src); top.Controls.Add(tabs);

            var mid = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(14), Theme.S(10), Theme.S(14), Theme.S(4)) };
            tFilter = Tb("filter"); tFilter.Dock = DockStyle.Top;
            var filterLbl = new Label { Text = "Search in the list", Dock = DockStyle.Top, Height = Theme.S(20), ForeColor = Theme.Muted };
            list = new DarkList { Dock = DockStyle.Fill, MultiSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            list.Columns.Add("Name", Theme.S(360)); list.Columns.Add("Group / country", Theme.S(200)); list.Columns.Add("Details", Theme.S(220));
            list.Resize += (s, e) => { int w = list.ClientSize.Width - list.Columns[0].Width - list.Columns[1].Width; if (w > 60) list.Columns[2].Width = w; };
            list.DrawColumnHeader += (s, e) =>
            {
                using (var b = new SolidBrush(Theme.Panel)) e.Graphics.FillRectangle(b, e.Bounds);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, list.Font, Rectangle.Inflate(e.Bounds, -Theme.S(6), 0), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            };
            list.DrawItem += (s, e) => { };
            list.DrawSubItem += (s, e) =>
            {
                using (var b = new SolidBrush(e.Item.Selected ? Theme.Selection : list.BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, list.Font, Rectangle.Inflate(e.Bounds, -Theme.S(6), 0), e.ColumnIndex == 0 ? Theme.Text : Theme.Muted,
                                      TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            list.VirtualMode = true;
            list.RetrieveVirtualItem += (s, e) =>
            {
                var it = shown[e.ItemIndex];
                e.Item = new ListViewItem(new[] { it.Display, it.Group ?? "", Details(it) });
            };
            list.DoubleClick += (s, e) => Send(true);
            mid.Controls.Add(list); mid.Controls.Add(new Panel { Dock = DockStyle.Top, Height = Theme.S(8) }); mid.Controls.Add(tFilter); mid.Controls.Add(filterLbl);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(84), BackColor = Theme.Side, Padding = new Padding(Theme.S(14), Theme.S(6), Theme.S(14), Theme.S(10)) };
            status = new Label { Dock = DockStyle.Top, Height = Theme.S(32), ForeColor = Theme.Muted, AutoEllipsis = true,
                                 Text = "FFmpeg Forge hosts no stream: the lists come from iptv-org and radio-browser.info. Some channels may be offline or only available in their country." };
            var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(40), FlowDirection = FlowDirection.RightToLeft };
            bClose = new FlatBtn("Close") { Width = Theme.S(100), Height = Theme.S(34), Margin = new Padding(Theme.S(8), 0, 0, 0) };
            bPlay = new FlatBtn("Play") { Primary = true, Icon = "play", Width = Theme.S(120), Height = Theme.S(34), Margin = new Padding(Theme.S(8), 0, 0, 0) };
            bAdd = new FlatBtn("Add to the queue") { Icon = "plus", Width = Theme.S(170), Height = Theme.S(34), Margin = new Padding(Theme.S(8), 0, 0, 0) };
            btns.Controls.AddRange(new Control[] { bClose, bPlay, bAdd });
            bottom.Controls.Add(btns); bottom.Controls.Add(status);

            Controls.Add(mid); Controls.Add(bottom); Controls.Add(top);
            tTv.Click += (s, e) => SetMode(0); tRadio.Click += (s, e) => SetMode(1); tUrl.Click += (s, e) => SetMode(2);
            bLoad.Click += (s, e) => LoadList();
            bAdd.Click += (s, e) => Send(false); bPlay.Click += (s, e) => Send(true); bClose.Click += (s, e) => Close();
            tFilter.TextChanged += (s, e) => ApplyFilter();
            tName.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { LoadList(); e.SuppressKeyPress = true; } };
            tTag.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { LoadList(); e.SuppressKeyPress = true; } };
            tUrlBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { LoadList(); e.SuppressKeyPress = true; } };
            SetMode(startMode);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        static string Details(MediaItem it)
        {
            if (!string.IsNullOrEmpty(it.Logo) && it.Logo.StartsWith("radio:")) return it.Logo.Substring(6);
            try { return new Uri(it.Url).Host; } catch { return ""; }
        }

        void SetMode(int m)
        {
            mode = m;
            pTv.Visible = m == 0; pRadio.Visible = m == 1; pUrl.Visible = m == 2;
            tTv.Toggled = m == 0; tRadio.Toggled = m == 1; tUrl.Toggled = m == 2;
            bLoad.Text = m == 1 ? "Search" : "Load"; bLoad.Invalidate();
        }

        void LoadList()
        {
            int my = ++gen;
            string url = null; string radioQuery = null;
            if (mode == 0)
            {
                int i = cTv.SelectedIndex;
                var cs = Countries.OrderBy(x => x[1]).ToList();
                if (i <= 0) url = "https://iptv-org.github.io/iptv/index.m3u";
                else if (i <= cs.Count) url = "https://iptv-org.github.io/iptv/countries/" + cs[i - 1][0] + ".m3u";
                else url = "https://iptv-org.github.io/iptv/categories/" + Categories[i - 1 - cs.Count] + ".m3u";
            }
            else if (mode == 1)
            {
                var q = new List<string> { "limit=500", "hidebroken=true", "order=clickcount", "reverse=true" };
                if (tName.Text.Trim().Length > 0) q.Add("name=" + Uri.EscapeDataString(tName.Text.Trim()));
                if (tTag.Text.Trim().Length > 0) q.Add("tag=" + Uri.EscapeDataString(tTag.Text.Trim().ToLowerInvariant()));
                if (cCountry.SelectedIndex > 0) q.Add("countrycode=" + Countries.OrderBy(x => x[1]).ToList()[cCountry.SelectedIndex - 1][0].Replace("uk", "gb").ToUpperInvariant());
                radioQuery = string.Join("&", q.ToArray());
            }
            else
            {
                url = tUrlBox.Text.Trim();
                if (!Playlists.IsUrl(url)) { status.Text = "Type a full address, starting with http://, https://, rtsp://, rtmp://, udp:// or srt://"; return; }
                if (!Playlists.IsPlaylistPath(url) && !url.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
                {
                    // a stream address: offered as one entry
                    SetItems(new List<MediaItem> { new MediaItem(url) }, "1 stream.");
                    return;
                }
            }
            status.Text = "Loading…"; bLoad.Enabled = false;
            new Thread(() =>
            {
                List<MediaItem> items = null; string err = null;
                try
                {
                    if (radioQuery != null) items = Radio(radioQuery);
                    else
                    {
                        items = Playlists.Load(url);
                        if (items == null) items = new List<MediaItem> { new MediaItem(url, "HLS stream") };   // an HLS stream itself
                    }
                }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (my != gen || IsDisposed) return;
                        bLoad.Enabled = true;
                        if (err != null) { status.Text = "Could not load the list: " + err; return; }
                        SetItems(items, items.Count.ToString("N0", CultureInfo.CurrentCulture) + (mode == 1 ? " stations." : " entries."));
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }

        /// radio-browser.info: a mirror chosen by the "all" name (DNS round robin), stations sorted by popularity.
        static List<MediaItem> Radio(string query)
        {
            string text = Playlists.Download("https://all.api.radio-browser.info/json/stations/search?" + query, 16 << 20);
            var l = new List<MediaItem>();
            var arr = Json.Parse(text) as List<object>;
            if (arr == null) return l;
            foreach (var o in arr)
            {
                string u = Json.Str(o, "url_resolved"); if (string.IsNullOrEmpty(u)) u = Json.Str(o, "url");
                if (string.IsNullOrEmpty(u)) continue;
                string codec = Json.Str(o, "codec") ?? "", br = Json.Str(o, "bitrate") ?? "0", tags = Json.Str(o, "tags") ?? "";
                string det = (codec + (br != "0" ? " " + br + " kb/s" : "") + (tags.Length > 0 ? " · " + tags.Replace(",", ", ") : "")).Trim();
                l.Add(new MediaItem(u, (Json.Str(o, "name") ?? "").Trim(), Json.Str(o, "country")) { Logo = "radio:" + det });
            }
            return l;
        }

        void SetItems(List<MediaItem> items, string msg)
        {
            all = items ?? new List<MediaItem>();
            status.Text = msg + "  Double-click to play; several can be selected and added to the queue.";
            ApplyFilter();
        }

        void ApplyFilter()
        {
            string f = tFilter.Text.Trim();
            shown = f.Length == 0 ? all : all.Where(x => (x.Display ?? "").IndexOf(f, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                                                       (x.Group ?? "").IndexOf(f, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                                                       (x.Logo ?? "").IndexOf(f, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            list.VirtualListSize = shown.Count;
            list.Invalidate();
        }

        void Send(bool play)
        {
            var sel = list.SelectedIndices.Cast<int>().Where(i => i < shown.Count).Select(i => shown[i]).ToList();
            if (sel.Count == 0 && shown.Count == 1) sel.Add(shown[0]);
            if (sel.Count == 0) { status.Text = "Select one or more entries first."; return; }
            // radio entries keep their details in the queue's group column
            var copy = sel.Select(x => new MediaItem(x.Url, x.Title, x.Group) { Logo = x.Logo != null && x.Logo.StartsWith("radio:") ? null : x.Logo }).ToList();
            deliver(copy, play);
            status.Text = copy.Count + " added to the Forge Player queue.";
        }
    }
}
