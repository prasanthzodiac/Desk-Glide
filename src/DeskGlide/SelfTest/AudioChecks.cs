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
    var jn = new JitterBuf(); jn.Starved(-2000000000); jn.Resumed(-1999999950); Check(jn.Gaps == 1 && jn.Target == 4, "sound buffer adapts after 25 days without a restart too (negative tick count)");
    Dg.Muted.Add("no such app"); Dg.MuteOthers(false, Environment.ProcessId); Check(Dg.Muted.Remove("no such app"), "unmute: an app that isn't there now is kept for later, and no error without a speaker");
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
    OpusChecks(); HeadphoneChecks();
  }

  // Opus: a second of a test tone through encoder, packet, decoder stays close to the original at a fraction of PCM's size;
  // PCM and Opus packets mixed both play; a lost packet is concealed, a late one dropped; only a peer naming 'opus' gets it
  static void OpusChecks() {
    const int rate = 48000, ch = 2, frame = rate / 100, frames = 100;
    var tone = new short[frame * ch * frames];
    for (int i = 0; i < frame * frames; i++) {   // 440 Hz left, 660 + 1250 Hz right, about -10 dB
      tone[2 * i] = (short)(10000 * Math.Sin(2 * Math.PI * 440 * i / rate));
      tone[2 * i + 1] = (short)(6000 * Math.Sin(2 * Math.PI * 660 * i / rate) + 4000 * Math.Sin(2 * Math.PI * 1250 * i / rate));
    }
    var enc = Dg.NewOpusEncoder(rate, ch); var dec = new Dg.OpusIn(); var buf = new byte[32640];
    var pcm = new byte[frame * ch * 2]; var outp = new List<short>(); long wire = 0, pcmWire = 0; int r, c; bool opus;
    var we = Dg.NewOpusEncoder(rate, ch); var wd = new Dg.OpusIn();   // warm up (JIT) on another pair, so the time below is the steady cost
    for (int f = 0; f < 50; f++) { Buffer.BlockCopy(tone, f * pcm.Length, pcm, 0, pcm.Length); wd.Decode(Dg.OpenPacket(Pk, Dg.MakeOpusPacket(Pk, we, rate, ch, (ushort)f, pcm, pcm.Length), out r, out c, out opus), r, c, buf); }
    var cpu = Stopwatch.StartNew();
    for (int f = 0; f < frames; f++) {
      Buffer.BlockCopy(tone, f * pcm.Length, pcm, 0, pcm.Length);
      byte[] pkt = Dg.MakeOpusPacket(Pk, enc, rate, ch, (ushort)f, pcm, pcm.Length), d = Dg.OpenPacket(Pk, pkt, out r, out c, out opus);
      if (d == null || !opus || r != rate || c != ch) { Check(false, "Opus packet opens as Opus"); return; }
      int n = dec.Decode(d, r, c, buf);
      for (int i = 0; i < n / 2; i++) outp.Add(BitConverter.ToInt16(buf, 2 * i));
      wire += pkt.Length;
    }
    double ms = cpu.Elapsed.TotalMilliseconds;   // encode, encrypt, decrypt and decode 1 s of stereo
    for (int f = 0; f < frames; f++) pcmWire += Dg.MakePacket(Pk, rate, ch, (ushort)f, pcm, pcm.Length).Length;
    // the decoder's output is a few ms behind: find that delay, then compare (signal to noise, after the first 100 ms)
    int best = 0; double bestSnr = double.MinValue;
    for (int lag = 0; lag <= 480; lag++) {
      double sig = 0, err = 0;
      for (int i = rate / 10; i < frame * frames - lag; i++) for (int k = 0; k < 2; k++) { double a = tone[2 * i + k], b = outp[2 * (i + lag) + k]; sig += a * a; err += (a - b) * (a - b); }
      double snr = 10 * Math.Log10(sig / Math.Max(err, 1)); if (snr > bestSnr) { bestSnr = snr; best = lag; }
    }
    double kbps = wire * 8 / 1000.0, pcmKbps = pcmWire * 8 / 1000.0;
    Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "opus: 48 kHz stereo, 10 ms frames: {0:0} kbit/s on the wire ({1} bytes per packet) vs PCM {2:0} kbit/s ({3} bytes per 10 ms); SNR {4:0.0} dB, delay {5} samples; {6:0} ms CPU per second of sound",
      kbps, wire / frames, pcmKbps, pcmWire / frames, bestSnr, best, ms));
    Check(outp.Count == tone.Length, "Opus decodes 10 ms per packet: " + outp.Count);
    Check(bestSnr >= 12, "Opus round trip close to the tone: SNR " + bestSnr.ToString("0.0") + " dB");
    Check(wire * 6 < pcmWire && kbps < 200, "Opus much smaller than PCM: " + (int)kbps + " vs " + (int)pcmKbps + " kbit/s");

    // a DeskGlide 5 receiver (channels must be 1 or 2) refuses Opus packets; a 6 receiver tells them apart and plays both
    byte[] op = Dg.MakeOpusPacket(Pk, enc, rate, ch, 200, pcm, pcm.Length), od = Dg.OpenPacket(Pk, op, out r, out c, out opus);
    int raw = BitConverter.ToUInt16(od, 4);
    Check(opus && c == 2 && raw != 1 && raw != 2, "DeskGlide 5 refuses Opus (channels field " + raw + ")");
    var pp = new byte[1152]; Array.Fill(pp, (byte)0x41);
    byte[] pd = Dg.OpenPacket(Pk, Dg.MakePacket(Pk, rate, ch, 201, pp, pp.Length), out r, out c, out opus);
    Check(pd != null && !opus && c == 2 && pd.Length == 8 + 1152 && pd[8] == 0x41, "PCM packet (DeskGlide 5 sender) still plays as PCM");
    byte[] od2 = Dg.OpenPacket(Pk, Dg.MakeOpusPacket(Pk, enc, rate, ch, 202, pcm, pcm.Length), out r, out c, out opus);
    var dm = new Dg.OpusIn(); int n1 = dm.Decode(od, rate, ch, buf), n2 = dm.Decode(od2, rate, ch, buf);
    Check(opus && n1 == pcm.Length && n2 == 2 * pcm.Length && dm.Concealed == 1, "Opus after PCM decodes (the PCM packet's seq reads as one frame to conceal): " + n1 + " " + n2 + " " + dm.Concealed);
    // loss: 3 packets lost -> 3 frames concealed before the next; late or repeated -> dropped; a long gap -> no concealment
    var dl = new Dg.OpusIn(); var ps = new byte[10][];
    for (int i = 0; i < 10; i++) ps[i] = Dg.OpenPacket(Pk, Dg.MakeOpusPacket(Pk, enc, rate, ch, (ushort)(65530 + i), pcm, pcm.Length), out r, out c, out opus);
    int a0 = dl.Decode(ps[0], rate, ch, buf), a4 = dl.Decode(ps[4], rate, ch, buf), late = dl.Decode(ps[2], rate, ch, buf), dup = dl.Decode(ps[4], rate, ch, buf);
    Check(a0 == pcm.Length && a4 == 4 * pcm.Length && dl.Concealed == 3 && late == 0 && dup == 0, "lost packets concealed, late ones dropped: " + a4 + " " + dl.Concealed + " " + late + " " + dup);
    int a9 = dl.Decode(ps[9], rate, ch, buf);   // 65539 wraps to 3: 4 lost across the wrap
    Check(a9 == 5 * pcm.Length && dl.Concealed == 7, "concealment across the seq wrap: " + a9);
    byte[] far = Dg.OpenPacket(Pk, Dg.MakeOpusPacket(Pk, enc, rate, ch, 1000, pcm, pcm.Length), out r, out c, out opus);
    Check(dl.Decode(far, rate, ch, buf) == pcm.Length && dl.Concealed == 7, "after a long pause nothing is concealed");
    byte[] restart = Dg.OpenPacket(Pk, Dg.MakeOpusPacket(Pk, enc, rate, ch, 0, pcm, pcm.Length), out r, out c, out opus);
    Check(dl.Decode(restart, rate, ch, buf) == pcm.Length && dl.Concealed == 7, "the other PC restarted (seq from 0 again): plays at once");
    Check(Dg.OpenPacket(Pk, Dg.MakePacket(Pk, 44100, ch | Dg.Opus, 1, new byte[] { 1, 2, 3 }, 3), out r, out c, out opus) == null
          && Dg.OpenPacket(Pk, Dg.MakePacket(Pk, rate, 3 | Dg.Opus, 1, new byte[] { 1, 2, 3 }, 3), out r, out c, out opus) == null
          && Dg.OpenPacket(Pk, Dg.MakePacket(Pk, rate, 2 | 0x200, 1, new byte[] { 1, 2, 3, 4 }, 4), out r, out c, out opus) == null, "Opus at a rate it can't have, 3 channels or an unknown codec refused");

    // who gets Opus: only a peer whose cx names it (DeskGlide 5 sends no cx), and only at an Opus rate (44.1 kHz stays PCM)
    var cfg = new Config { Peer = "PC-B" };
    bool sixPeer = Ps.StrList(Json(Rules.StateJson(cfg, S, "PC-A"))["cx"]).Contains("opus"), fivePeer = Ps.StrList(null).Contains("opus");
    Check(sixPeer && Dg.UseOpus(sixPeer, 48000) && !Dg.UseOpus(fivePeer, 48000) && !Dg.UseOpus(true, 44100), "Opus only to a peer announcing it, at 48 kHz; PCM to DeskGlide 5");
  }

  // Headphones follow: which speakers count as headphones, and when the setting moves (settled for 3 s; once each way)
  static void HeadphoneChecks() {
    Check(Dg.IsHeadphones(3, "Headphones (OnePlus Nord Buds 3r)", "BTHENUM", false) && Dg.IsHeadphones(5, "Headset (OnePlus Nord Buds 3r Hands-Free)", "BTHHFENUM", false)
          && Dg.IsHeadphones(3, "Realtek HD Audio 2nd output (Realtek(R) Audio)", "HDAUDIO", false), "headphones and headsets by form factor (jack, Bluetooth)");
    Check(Dg.IsHeadphones(1, "Speakers (Logi USB Headset H340)", "USB", true) && !Dg.IsHeadphones(1, "Speakers (Logi USB Headset H340)", "USB", false), "a USB headset counts once it is the default speaker");
    Check(!Dg.IsHeadphones(3, "CABLE Input (VB-Audio Virtual Cable)", "ROOT", true) && !Dg.IsHeadphones(5, "CABLE In 16ch (VB-Audio Virtual Cable)", "ROOT", true)
          && !Dg.IsHeadphones(1, "Speakers (Realtek(R) Audio)", "HDAUDIO", true) && !Dg.IsHeadphones(1, "Speakers (USB Audio Device)", "USB", true)
          && !Dg.IsHeadphones(9, "MAG 275QF X30 (NVIDIA High Definition Audio)", "HDAUDIO", true) && !Dg.IsHeadphones(1, "Headset speakers (HD Audio)", "HDAUDIO", true), "VB-Cable, speakers and monitors aren't headphones");
    Check(Dg.WatchEndpoints() && Dg.HeadphonesHere() != null, "Windows tells about speakers coming and going, and which are headphones");

    var cfg = new Config { Peer = "PC-B", Hp = "PC-B" }; var h = new HpSense(); long t = 1000000;
    bool none = h.Step(false, t, "PC-A", cfg) == null && h.Step(true, t + 100, "PC-A", cfg) == null && h.Step(true, t + 2000, "PC-A", cfg) == null
             && h.Step(false, t + 2500, "PC-A", cfg) == null && h.Step(true, t + 2600, "PC-A", cfg) == null && h.Step(true, t + 5000, "PC-A", cfg) == null;
    Check(none && h.Step(true, t + 5700, "PC-A", cfg) == "here" && h.Step(true, t + 9000, "PC-A", cfg) == null, "plugged in: taken once it holds 3 s, a Bluetooth flap restarts the wait");
    cfg.Hp = "PC-A";
    Check(h.Step(false, t + 10000, "PC-A", cfg) == null && h.Step(false, t + 13100, "PC-A", cfg) == "gone" && h.Step(false, t + 20000, "PC-A", cfg) == null, "unplugged from the headphones PC: said once, setting kept");
    Check(h.Step(true, t + 21000, "PC-A", cfg) == null && h.Step(true, t + 24100, "PC-A", cfg) == null, "plugged in where the setting already is: nothing to do");
    cfg.Hp = ""; h = new HpSense(); h.Step(false, t, "PC-A", cfg); h.Step(true, t + 1, "PC-A", cfg);
    Check(h.Step(true, t + 3001, "PC-A", cfg) == "here", "no headphones PC chosen yet: taken");
    cfg.Hp = "PC-A"; Check(new HpSense().Step(true, t, "PC-A", cfg) == null, "already plugged in at start: only remembered");
    cfg.Hp = "PC-B"; cfg.HpAuto = false; h = new HpSense(); h.Step(false, t, "PC-A", cfg); h.Step(true, t + 1, "PC-A", cfg);
    Check(h.Step(true, t + 5000, "PC-A", cfg) == null && cfg.Hp == "PC-B", "headphones follow off: setting left alone");
    Check(new Config().HpAuto && Config.Load(Path.Combine(Tmp, "none.json"), "PC-A").HpAuto, "headphones follow on by default");
  }
}
