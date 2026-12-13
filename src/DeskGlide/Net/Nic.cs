namespace DeskGlide;

// The network adapter to reach the other PC through: one whose subnet holds it; a real one before a virtual one.
public static class Nic {
  public static bool Virtual(string desc) { return System.Text.RegularExpressions.Regex.IsMatch(desc ?? "", "Hyper-V|VirtualBox|VMware|vEthernet|WSL|Npcap|Loopback|Virtual|TAP-|Tailscale|ZeroTier|WireGuard", System.Text.RegularExpressions.RegexOptions.IgnoreCase); }
  static bool In(IPAddress a, IPAddress ip, IPAddress mask) {   // a is in ip's subnet
    byte[] p = a.GetAddressBytes(), b = ip.GetAddressBytes(), m = mask.GetAddressBytes(); bool same = p.Length == 4 && b.Length == 4 && m.Length == 4;
    for (int k = 0; same && k < 4; k++) same = (b[k] & m[k]) == (p[k] & m[k]);
    return same;
  }
  public static int Pick(IPAddress peer, int[] index, IPAddress[] ip, IPAddress[] mask, bool[] virt) {   // -1 = leave it to Windows' routing
    if (peer.GetAddressBytes().Length != 4 || IPAddress.IsLoopback(peer)) return -1;
    int best = -1; bool bestVirt = true;
    for (int i = 0; i < index.Length; i++) if (In(peer, ip[i], mask[i]) && (best < 0 || (bestVirt && !virt[i]))) { best = index[i]; bestVirt = virt[i]; }
    return best;
  }
  // A second path (Ethernet + Wi-Fi): another of the other PC's addresses, reached through a real adapter other than the first one's
  public static IPAddress Second(IPAddress[] theirs, IPAddress first, int firstIf, int[] index, IPAddress[] ip, IPAddress[] mask, bool[] virt, out int via) {
    via = -1;
    foreach (var a in theirs) {
      if (a.Equals(first) || IPAddress.IsLoopback(a)) continue;
      for (int i = 0; i < index.Length; i++) if (index[i] != firstIf && !virt[i] && In(a, ip[i], mask[i])) { via = index[i]; return a; }
    }
    return null;
  }
  // This PC's IPv4 adapters (index, address, mask, virtual?, wireless?)
  public static void List(out int[] index, out IPAddress[] ip, out IPAddress[] mask, out bool[] virt, out bool[] wifi) {
    var idx = new List<int>(); var ips = new List<IPAddress>(); var mk = new List<IPAddress>(); var vt = new List<bool>(); var wf = new List<bool>();
    foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()) {
      if (ni.OperationalStatus != OperationalStatus.Up) continue;
      IPv4InterfaceProperties p4; try { p4 = ni.GetIPProperties().GetIPv4Properties(); } catch { continue; }
      if (p4 == null) continue;
      foreach (var u in ni.GetIPProperties().UnicastAddresses)
        if (u.Address.AddressFamily == AddressFamily.InterNetwork && u.IPv4Mask != null) {
          idx.Add(p4.Index); ips.Add(u.Address); mk.Add(u.IPv4Mask); vt.Add(Virtual(ni.Description + " " + ni.Name)); wf.Add(ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
        }
    }
    index = idx.ToArray(); ip = ips.ToArray(); mask = mk.ToArray(); virt = vt.ToArray(); wifi = wf.ToArray();
  }
  public static int ForPeer(IPAddress peer) { int[] i; IPAddress[] a, m; bool[] v, w; List(out i, out a, out m, out v, out w); return Pick(peer, i, a, m, v); }
}
