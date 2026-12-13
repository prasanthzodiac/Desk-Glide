using System.Linq;

namespace DeskGlide;

// Sound and microphone: encrypted packets, volume, what plays where and why, the audio port's keepalive, the jitter buffer
public static partial class SelfTest {
  static void AudioChecks() {
    // audio packets: encrypted (session key from a per-stream nonce, random IV each), anything else refused
    byte[] k = Pk, k2 = K2; int r, ch;
    byte[] Pkt(byte[] key, int rate, int chans, int bytes) { var pcm = new byte[Math.Max(bytes, 1)]; Array.Fill(pcm, (byte)0x41); return Dg.MakePacket(key, rate, chans, 7, pcm, bytes); }
    byte[] good = Pkt(k, 48000, 2, 1152), d = Dg.OpenPacket(k, good, out r, out ch);
    Check(d != null && r == 48000 && ch == 2 && d.Length == 8 + 1152 && d[8] == 0x41 && BitConverter.ToUInt16(d, 6) == 7, "stereo packet round trip");
    Check(!Encoding.ASCII.GetString(good).Contains("AAAAAAAA") && good.Length <= 16 + 8 + 1152 + Dg.CryptoOverhead, "audio is encrypted, small overhead");
    Check(Dg.OpenPacket(k, Pkt(k, 44100, 1, 2), out r, out ch) != null && r == 44100 && ch == 1, "mono packet round trip");
    byte[] g2 = Pkt(k, 48000, 2, 1152); Dg.NewAudioSession(); byte[] g3 = Pkt(k, 48000, 2, 1152);
    Check(H(good[0..16]) == H(g2[0..16]) && H(good[16..32]) != H(g2[16..32]) && H(g3[0..16]) != H(good[0..16]), "same stream nonce, new IV per packet, new nonce per stream");
    Check(Dg.OpenPacket(k, g3, out r, out ch) != null && Dg.OpenPacket(k, good, out r, out ch) != null, "receiver follows a new stream");
    foreach (int i in new[] { 3, 20, 100, good.Length - 1 }) { var bad = (byte[])good.Clone(); bad[i] ^= 1; Check(Dg.OpenPacket(k, bad, out r, out ch) == null, "tampered audio byte " + i + " accepted"); }
    Check(Dg.OpenPacket(k2, Pkt(k, 48000, 2, 1152), out r, out ch) == null, "audio with wrong key accepted");
    Check(Dg.OpenPacket(k, Pkt(k, 48000, 2, 3), out r, out ch) == null, "odd length accepted");
    Check(Dg.OpenPacket(k, Pkt(k, 48000, 6, 12), out r, out ch) == null, "6 channels accepted");
    Check(Dg.OpenPacket(k, Pkt(k, 1, 2, 4), out r, out ch) == null, "bad sample rate accepted");
    Check(Dg.OpenPacket(k, new byte[] { 1, 2, 3 }, out r, out ch) == null, "short packet accepted");
    var old = new byte[8 + 1152 + 8]; BitConverter.GetBytes(48000).CopyTo(old, 0); old[4] = 2;
    Check(Dg.OpenPacket(k, old, out r, out ch) == null, "DeskGlide 3 plain packet accepted");
    Check(Dg.ToPcm16(2.0f) == 32767 && Dg.ToPcm16(-2.0f) == -32768 && Dg.ToPcm16(0) == 0, "clipping");

    // volume: the receiver scales samples, the 8-byte header is untouched
    var pcm = new byte[12]; pcm[0] = 9; short[] vals = { 1000, -1000, 32767, -32768 };
    for (int i = 0; i < 4; i++) BitConverter.GetBytes(vals[i]).CopyTo(pcm, 4 + 2 * i);
    string Samples(byte[] buf) { return string.Join(",", new[] { 0, 1, 2, 3 }.Select(i => BitConverter.ToInt16(buf, 4 + 2 * i))); }
    var v = (byte[])pcm.Clone(); Dg.Scale(v, 4, 8, 0.5f); Check(Samples(v) == "500,-500,16383,-16384" && v[0] == 9, "volume 50%");
    v = (byte[])pcm.Clone(); Dg.Scale(v, 4, 8, 1); Check(Samples(v) == "1000,-1000,32767,-32768", "volume 100% changed samples");
    v = (byte[])pcm.Clone(); Dg.Scale(v, 4, 8, 0); Check(Samples(v) == "0,0,0,0", "volume 0%");

    // why sound is or isn't playing
    var q = new Config { Peer = "PC-B", Hp = "", Audio = "follow", Paused = false };
    Check(M(Rules.AudioStatus("PC-A", q, false, false, "me"), "pair"), "reason: not paired");
    Check(M(Rules.AudioStatus("PC-A", q, true, true, "me"), "headphones are plugged"), "reason: no headphones PC");
    q.Hp = "PC-A"; Check(M(Rules.AudioStatus("PC-A", q, true, false, "me"), "waiting for PC-B"), "reason: offline");
    Check(M(Rules.AudioStatus("PC-A", q, true, true, "me", 3), "update DeskGlide on PC-B"), "reason: DeskGlide 3 peer");
    Check(M(Rules.AudioStatus("PC-A", q, true, true, "peer"), "^You hear PC-B"), "status: playing the other PC");
    q.Hp = "PC-B"; Check(M(Rules.AudioStatus("PC-A", q, true, true, "me"), "headphones on PC-B"), "status: sending");
    q.Audio = "off"; Check(M(Rules.AudioStatus("PC-A", q, true, true, "me"), @"^Off\."), "reason: audio off");
    q.Paused = true; Check(M(Rules.AudioStatus("PC-A", q, true, true, "me"), "paused"), "reason: paused");
    // VB-Cable as the default speaker (its installer may set it): said first, here or on the other PC
    Check(Dg.IsVirtualCable("CABLE Input (VB-Audio Virtual Cable)") && Dg.IsVirtualCable("CABLE In 16ch (VB-Audio Virtual Cable)") && !Dg.IsVirtualCable("Speakers (Senary Audio)") && !Dg.IsVirtualCable(""), "VB-Cable recognised as a speaker");
    Check(M(Rules.OutWarning(true, "CABLE Input (VB-Audio Virtual Cable)", false, "PC-B", "follow"), "this PC's sound into CABLE Input") && M(Rules.OutWarning(false, "", true, "PC-B", "both"), "^PC-B plays its sound into VB-Cable")
          && Rules.OutWarning(true, "x", true, "PC-B", "off") == "" && Rules.OutWarning(false, "", false, "PC-B", "follow") == "", "VB-Cable speaker warning: here, there, not when sound is off");

    // one socket on the audio port both ways, so a firewall that blocks the port lets the other PC's answer in; while
    // receiving, a keepalive from that port keeps it open; arriving keepalives aren't counted as bad packets
    int ap = 47700 + Pid % 200;
    using (var pu = new UdpClient(0)) {
      pu.Client.ReceiveTimeout = 3000;
      Dg.Key = Pk; Dg.Target = new IPEndPoint(IPAddress.Loopback, ((IPEndPoint)pu.Client.LocalEndPoint).Port); Dg.RecvMode = Dg.Sound; Dg.StartAudio(ap);
      var ep = new IPEndPoint(IPAddress.Any, 0); byte[] ka = null; try { ka = pu.Receive(ref ep); } catch { }
      Check(ka != null && Encoding.ASCII.GetString(ka) == "DGKA" && ep.Port == ap, "audio keepalive sent from the audio port itself: " + ep.Port);
      int bad = Dg.Bad; pu.Send(ka, ka.Length, "127.0.0.1", ap); Thread.Sleep(300);
      Check(Dg.Bad == bad, "audio keepalive ignored on arrival, not counted as bad");
      Dg.RecvMode = 0; Dg.Target = null; Dg.Key = null;
    }
    // sound buffer: a short dry spell (late packets) grows it, silence doesn't, a calm half minute shrinks it, never past 120 ms
    var jb = new JitterBuf(); int t = 1000000; jb.Starved(t); jb.Resumed(t + 50); int b1 = jb.Target;
    jb.Starved(t + 100); jb.Resumed(t + 5000); int b2 = jb.Target;
    for (int i = 0; i < 10; i++) { jb.Starved(t + 6000); jb.Resumed(t + 6040); } int b3 = jb.Target;
    jb.Tick(t + 40000); int b4 = jb.Target;
    Check(b1 == 4 && b2 == 4 && b3 == JitterBuf.Max && b4 == JitterBuf.Max - 1 && jb.Gaps == 11, "sound buffer adapts: " + b1 + " " + b2 + " " + b3 + " " + b4 + " gaps " + jb.Gaps);

    // microphone: who sends and plays what, and why not
    q = new Config { Peer = "PC-B", Hp = "PC-A", Audio = "follow", Mic = "follow", Paused = false };
    var m = Rules.AudioModes("PC-A", q, true, "me", 4, true, -1); Check(m.Recv == 1 && m.Send == 0, "headphones PC, mouse here: sound in, mic stays");
    m = Rules.AudioModes("PC-A", q, true, "peer", 4, true, -1); Check(m.Recv == 1 && m.Send == 2, "headphones PC, mouse there: mic goes");
    m = Rules.AudioModes("PC-A", q, true, "peer", 4, false, -1); Check(m.Send == 0, "mic sent although the other PC has no VB-Cable");
    m = Rules.AudioModes("PC-A", q, true, "peer", 3, true, -1); Check(m.Send == 0 && m.Recv == 0, "sound or mic with DeskGlide 3 (it can't decrypt)");
    q.Mic = "always"; m = Rules.AudioModes("PC-A", q, true, "me", 4, true, -1); Check(m.Send == 2, "mic always");
    q.Hp = "PC-B"; m = Rules.AudioModes("PC-A", q, true, "me", 4, false, 3); Check(m.Send == 1 && m.Recv == 2 && m.Dev == 3, "other PC: sound out, mic into CABLE Input");
    m = Rules.AudioModes("PC-A", q, true, "me", 4, false, -1); Check(m.Send == 1 && m.Recv == 0, "mic played without VB-Cable");
    q.Audio = "off"; q.Mic = "off"; m = Rules.AudioModes("PC-A", q, true, "me", 4, true, 3); Check(m.Send == 0 && m.Recv == 0, "all off");
    q.Mic = "follow"; q.Paused = true; Check(Rules.AudioModes("PC-A", q, true, "me", 4, true, 3).Recv == 0 && M(Rules.MicStatus("PC-A", q, true, true, "me", 4, true, 3), "paused"), "paused");
    q.Paused = false;
    Check(M(Rules.MicStatus("PC-A", q, true, true, "me", 4, false, -1), "install VB-Audio Virtual Cable on this PC"), "mic: VB-Cable missing here");
    q.Hp = "PC-A"; Check(M(Rules.MicStatus("PC-A", q, true, true, "me", 4, false, -1), "install VB-Audio Virtual Cable on PC-B"), "mic: VB-Cable missing there");
    Check(M(Rules.MicStatus("PC-A", q, true, true, "me", 4, true, -1), "stays here") && M(Rules.MicStatus("PC-A", q, true, true, "peer", 4, true, -1), "goes to PC-B"), "mic: follow");
    Check(M(Rules.MicStatus("PC-A", q, true, true, "me", 3, true, -1), "update DeskGlide"), "mic: DeskGlide 3 peer");
  }
}
