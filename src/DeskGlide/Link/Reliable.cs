namespace DeskGlide;

// Keys, buttons and the wheel: numbered, sent a second time 5 ms later unless acknowledged by then, resent every timeout
// until acknowledged (never given up while the link lives), delivered once and in order.
public class Reliable {
  public const int Dup = 5;
  public class Item { public uint Seq; public byte[] Data; public long SentAt; public int Sends = 1; }
  uint next = 1, rxNext = 1;
  readonly List<Item> outq = new List<Item>(); readonly Dictionary<uint, byte[]> early = new Dictionary<uint, byte[]>();
  public uint Ack { get { return rxNext - 1; } }   // everything up to here arrived
  public int Pending { get { return outq.Count; } }
  public Item Add(byte[] data, long now) { var it = new Item { Seq = next++, Data = data, SentAt = now }; outq.Add(it); return it; }
  public void Acked(uint ack) { outq.RemoveAll(i => (int)(ack - i.Seq) >= 0); }
  public List<Item> Due(long now, int rto) {
    var o = new List<Item>();
    foreach (var i in outq) if (now - i.SentAt >= (i.Sends == 1 ? Dup : rto)) { i.SentAt = now; i.Sends++; o.Add(i); }
    return o;
  }
  public List<byte[]> Got(uint seq, byte[] data) {   // what can be delivered now, in order
    var o = new List<byte[]>(); int ahead = (int)(seq - rxNext);
    if (ahead < 0 || ahead > 4096) return o;   // a duplicate, or nonsense
    early[seq] = data;
    byte[] d; while (early.TryGetValue(rxNext, out d)) { early.Remove(rxNext); o.Add(d); rxNext++; }
    return o;
  }
}
