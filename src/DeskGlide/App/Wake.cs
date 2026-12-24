using System.Linq;
using System.Text.RegularExpressions;

namespace DeskGlide;

// Wake-on-LAN: the other PC's MAC address (it announces the one it talks on, 'mac'; a 5.x PC doesn't, then this PC's ARP
// table), and the magic packet when the user reaches for the other PC while it sleeps. The pure parts are in the self-test.
public static class Wol {
  static bool Ok(byte[] b) { return b != null && b.Length == 6 && b.Any(x => x != 0) && (b[0] & 1) == 0; }   // not empty, broadcast or multicast
  // "AA-BB-CC-DD-EE-FF", "aa:bb:cc:dd:ee:ff" or "AABBCCDDEEFF" -> 6 bytes, else null
  public static byte[] ParseMac(string s) {
    string t = (s ?? "").Trim();
    if (!Regex.IsMatch(t, "^[0-9A-Fa-f]{2}([-:]?[0-9A-Fa-f]{2}){5}$")) return null;
    var b = Convert.FromHexString(Regex.Replace(t, "[-:]", ""));
    return Ok(b) ? b : null;
  }
  public static string MacText(byte[] b) { return Ok(b) ? BitConverter.ToString(b) : ""; }   // "AA-BB-CC-DD-EE-FF"
  public static byte[] Packet(byte[] mac) {   // the magic packet: 6 x 0xFF, then the MAC 16 times
    var p = new byte[102];
    for (int i = 0; i < 6; i++) p[i] = 0xFF;
    for (int r = 0; r < 16; r++) Buffer.BlockCopy(mac, 0, p, 6 + r * 6, 6);
    return p;
  }
  // Time to wake it: allowed, its MAC known, unseen for over 30 s, and not woken in the last minute
  public static bool Due(bool on, string mac, DateTime seen, DateTime woke, DateTime now) {
    return on && ParseMac(mac) != null && (now - seen).TotalSeconds > 30 && (now - woke).TotalSeconds >= 60;
  }
  // Where to send it (From: the local address to send from, null = let Windows pick): out of each adapter whose subnet holds the
  // other PC's last address, to 255.255.255.255 and that subnet's broadcast; none holds it: 255.255.255.255, and the address's /24
  // broadcast through the router (ponytail: the /24 is a guess; most routers drop directed broadcasts anyway)
  public static List<(IPAddress From, IPAddress To)> Targets(IPAddress peer, IPAddress[] ip, IPAddress[] mask) {
    var o = new List<(IPAddress, IPAddress)>();
    byte[] p = peer?.AddressFamily == AddressFamily.InterNetwork ? peer.GetAddressBytes() : null;
    for (int i = 0; p != null && i < ip.Length; i++) {
      byte[] a = ip[i].GetAddressBytes(), m = mask[i].GetAddressBytes(), bc = new byte[4]; bool same = true;
      for (int k = 0; k < 4; k++) { same &= (a[k] & m[k]) == (p[k] & m[k]); bc[k] = (byte)(p[k] | ~m[k]); }
      if (same && !IPAddress.IsLoopback(ip[i])) { o.Add((ip[i], IPAddress.Broadcast)); o.Add((ip[i], new IPAddress(bc))); }
    }
    if (o.Count == 0) {
      o.Add((null, IPAddress.Broadcast));
      if (p != null && !IPAddress.IsLoopback(peer)) o.Add((null, new IPAddress(new[] { p[0], p[1], p[2], (byte)255 })));
    }
    return o;
  }
  // What to say when waking it by itself, after `tries` earlier ones nobody answered: the user hears of the first, and once that
  // it doesn't work; the signal still goes out each time. "" = nothing
  public static string Tell(int tries, string peer) {
    return tries == 0 ? "Waking " + peer + "... (it needs Wake-on-LAN turned on in its BIOS and network adapter)"
      : tries == 3 ? peer + " didn't wake up after 3 tries. Turn it on by hand. To wake it from here, turn on Wake-on-LAN in its BIOS and network adapter, or turn waking off in Settings." : "";
  }
  public static int Send(byte[] mac, IPAddress peer) {   // to UDP ports 9 and 7 of each target; how many went out
    Nic.List(out int[] _, out IPAddress[] ip, out IPAddress[] mask, out bool[] _, out bool[] _);
    byte[] pk = Packet(mac); int sent = 0;
    foreach (var (from, to) in Targets(peer, ip, mask)) {
      try {
        using var u = new UdpClient(new IPEndPoint(from ?? IPAddress.Any, 0)) { EnableBroadcast = true };
        foreach (int port in new[] { 9, 7 }) { u.Send(pk, pk.Length, new IPEndPoint(to, port)); sent++; }
      } catch { }   // one dead adapter must not stop the rest
    }
    return sent;
  }
  // This PC's MAC on the adapter Windows reaches `peer` through (announced as 'mac'), or ""
  public static string MacToward(IPAddress peer) {
    if (peer?.AddressFamily != AddressFamily.InterNetwork || GetBestInterface(BitConverter.ToUInt32(peer.GetAddressBytes(), 0), out uint idx) != 0) return "";
    foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()) {
      try { if (ni.GetIPProperties().GetIPv4Properties()?.Index == idx) return MacText(ni.GetPhysicalAddress().GetAddressBytes()); } catch { }
    }
    return "";
  }
  // The other PC's MAC from the ARP table, or ""; only on this PC's own subnets (a routed address has none).
  // ponytail: SendARP blocks while it asks the network, but the other PC just talked to us, so it is cached
  public static string Arp(IPAddress peer) {
    if (peer?.AddressFamily != AddressFamily.InterNetwork || Nic.ForPeer(peer) < 0) return "";
    var b = new byte[6]; int len = 6;
    return SendARP(BitConverter.ToUInt32(peer.GetAddressBytes(), 0), 0, b, ref len) == 0 && len == 6 ? MacText(b) : "";
  }
  [DllImport("iphlpapi.dll")] static extern int SendARP(uint dest, uint src, byte[] mac, ref int len);
  [DllImport("iphlpapi.dll")] static extern int GetBestInterface(uint dest, out uint index);
}

public partial class AppCore {
  public void SetWake(bool on) { if (C.Wake != on) { C.Wake = on; SaveConfig(); } }   // this PC's own choice, not synced

  // The user reaches for the other PC (the mouse at its edge, its hotkey, Switch monitor now): wake it if it has been gone a while
  void AutoWake() {
    if (S.Link?.Up == true || S.Svc?["up"] == "1") { S.WakeTries = 0; return; }   // it answers on the keyboard and mouse link: awake
    var now = DateTime.UtcNow;
    if (Wol.Due(C.Wake, C.PeerMac, S.PeerSeen, S.WakeAt, now)) { WakePeer(Wol.Tell(S.WakeTries, PeerLabel)); S.WakeTries++; }
    else if (C.Wake && Paired && C.PeerMac == "" && (now - S.PeerSeen).TotalSeconds > 30)
      Once("nomac", "Can't wake " + PeerLabel + ": DeskGlide learns its network address once both PCs have been on together.");
  }
  public void WakePeer() { WakePeer(Wol.Tell(0, PeerLabel)); }   // the Health list's button
  void WakePeer(string tell) {
    var mac = Wol.ParseMac(C.PeerMac);
    if (mac == null) { Say("Can't wake " + PeerLabel + " yet: DeskGlide learns its network address once both PCs have been on together."); return; }
    S.WakeAt = DateTime.UtcNow;
    if (O.DryRun) { Say("dry run: would wake " + PeerLabel + " (" + C.PeerMac + ")"); return; }
    int n = Wol.Send(mac, S.PeerAddr ?? S.FixedIp);
    if (n == 0) Say("Can't wake " + PeerLabel + ": the network doesn't take the signal.", "error");
    else if (tell != "") Say(tell, "info");
  }
  // From each state message: the MAC it announces; a 5.x PC announces none, then the ARP table (every 5 minutes at most)
  void LearnMac(string announced, IPAddress from) {
    S.WakeTries = 0;   // it's awake
    string mac = Wol.MacText(Wol.ParseMac(announced));
    if (mac == "" && (DateTime.UtcNow - S.ArpAt).TotalMinutes >= 5) { S.ArpAt = DateTime.UtcNow; mac = Wol.Arp(from); }
    if (mac == "" || mac == C.PeerMac) return;
    C.PeerMac = mac; SaveConfig(); Say("The network address of " + PeerLabel + " is " + mac + " (to wake it).");
  }
  // The Health list's fix when the other PC isn't found: Windows' allowed apps list, and what to do there
  public string OpenFirewall() {
    Open("control.exe", "/name Microsoft.WindowsFirewall /page pageConfigureApps");
    return "In the window that opened, click Change settings, find DeskGlide (or click Allow another app and pick " + Environment.ProcessPath
      + "), tick Private, then OK. Do the same on " + PeerLabel + ".\n\nBoth PCs also need to treat your network as private: Windows Settings > Network & internet > the network's properties > Private network.";
  }
}
