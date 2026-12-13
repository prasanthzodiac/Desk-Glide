using System.Linq;
using System.Windows.Forms;

namespace DeskGlide;

// The tray icon (DeskGlide.ps1's NotifyIcon and Update-Menu): its picture follows S.IconState, its tooltip core.TrayText,
// its menu the settings; balloons for what core says with kind "error" or "info".
sealed class Tray : IDisposable {
  readonly AppCore core; readonly NotifyIcon icon;
  readonly Icon[] icons;   // ponytail: 4 HICONs, made once, never freed
  readonly ToolStripMenuItem mon, follow, both, off, hpMe, hpPeer, share, pause, start;

  public Tray(AppCore core, Action show) {
    this.core = core;
    int sz = SystemInformation.SmallIconSize.Width;
    icons = Enumerable.Range(0, 4).Select(i => { using var b = Dg.DrawIcon(sz, i); return Icon.FromHandle(b.GetHicon()); }).ToArray();
    var menu = new ContextMenuStrip();
    var open = Item(menu.Items, "Open DeskGlide", show); open.Font = new Font(open.Font, FontStyle.Bold);
    menu.Items.Add(new ToolStripSeparator());
    mon = Item(menu.Items, "Monitor follows mouse", () => core.SetMonitor(!core.C.Monitor));
    var audio = Item(menu.Items, "Sound", null);
    follow = Item(audio.DropDownItems, "Follow mouse", () => core.SetAudio("follow"));
    both = Item(audio.DropDownItems, "Hear both", () => core.SetAudio("both"));
    off = Item(audio.DropDownItems, "Off", () => core.SetAudio("off"));
    var hp = Item(menu.Items, "Headphones are plugged into", null);
    hpMe = Item(hp.DropDownItems, core.Name, () => core.SetHp(core.Name));
    hpPeer = Item(hp.DropDownItems, "the other PC", () => core.SetHp(core.C.Peer));
    share = Item(menu.Items, "Share a window...", () => { if (core.Sharing) core.StopShare(); else core.AskSharePick(); });   // the window lists the windows
    pause = Item(menu.Items, "Pause", () => core.SetPaused(!core.C.Paused));
    start = Item(menu.Items, "Start with Windows", () => core.SetStartup(!core.StartupOn));
    menu.Items.Add(new ToolStripSeparator());
    Item(menu.Items, "Quit", Application.Exit);
    menu.Opening += (s, e) => UpdateMenu();   // checkmarks as they are now, from either PC
    icon = new NotifyIcon { Icon = icons[3], Text = "DeskGlide", ContextMenuStrip = menu };
    icon.MouseDoubleClick += (s, e) => show();
    icon.BalloonTipClicked += (s, e) => show();
    icon.Visible = true;
    core.Said += (line, kind) => {   // line: "HH:mm:ss text"
      if (kind == "error" || kind == "info") icon.ShowBalloonTip(5000, "DeskGlide", line.Length > 9 ? line.Substring(9) : line, kind == "error" ? ToolTipIcon.Error : ToolTipIcon.Info);
    };
  }
  ToolStripMenuItem Item(ToolStripItemCollection items, string text, Action a) {
    var i = new ToolStripMenuItem(text);
    if (a != null) i.Click += (s, e) => core.Do(a);
    items.Add(i); return i;
  }

  void UpdateMenu() {
    var C = core.C; if (C == null) return;
    mon.Checked = C.Monitor; pause.Checked = C.Paused; start.Checked = core.StartupOn;
    follow.Checked = Ps.Eq(C.Audio, "follow"); both.Checked = Ps.Eq(C.Audio, "both"); off.Checked = Ps.Eq(C.Audio, "off");
    hpMe.Text = core.Name + " (this PC)"; hpMe.Checked = Ps.Eq(C.Hp, core.Name);
    hpPeer.Text = core.PeerLabel; hpPeer.Enabled = core.Paired; hpPeer.Checked = C.Hp != "" && Ps.Eq(C.Hp, C.Peer);
    share.Text = core.ShareMenuText(out bool can); share.Enabled = can;   // greyed with the reason: not paired, not connected, an older DeskGlide there
  }

  public void Refresh() {   // every tick (twice a second): cheap, both setters skip an unchanged value
    icon.Text = core.TrayText;
    var ic = icons[core.S.IconState]; if (icon.Icon != ic) icon.Icon = ic;
  }

  public void Dispose() { icon.Visible = false; icon.Dispose(); }
}
