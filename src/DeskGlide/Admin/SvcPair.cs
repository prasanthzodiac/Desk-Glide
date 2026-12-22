namespace DeskGlide;

// Pairing the other PC's service: an ECDH P-256 exchange carried in control messages (signed with the pairing key), checked
// by the user comparing a six-digit number on both PCs. Programs running as the user can read the pairing key, so it alone
// must not be enough: a program in the middle would show a different number. The setup sends only a hash of its public key
// (Commit) until it has the answer; a program in the middle that saw the key first could try keys until its number matched.
public class SvcPair : IDisposable {
  readonly ECDiffieHellmanCng ec = new ECDiffieHellmanCng(256);
  public byte[] Pub { get { return ec.PublicKey.ToByteArray(); } }
  // The service's key and the number to compare, from the offer's and the answer's public keys and the other side's; null if
  // theirs isn't a P-256 public key
  public byte[] Finish(byte[] offer, byte[] answer, byte[] theirs, out string check) {
    check = null;
    if (offer == null || answer == null || theirs == null || theirs.Length != 72) return null;
    try {
      ec.KeyDerivationFunction = ECDiffieHellmanKeyDerivationFunction.Hash; ec.HashAlgorithm = CngAlgorithm.Sha256;
      byte[] z; using (var k = ECDiffieHellmanCngPublicKey.FromByteArray(theirs, CngKeyBlobFormat.EccPublicBlob)) z = ec.DeriveKeyMaterial(k);
      byte[] both = Files.Cat(offer, answer);
      string n = (BitConverter.ToUInt32(Dg.SessionKey(z, "service check", both), 0) % 1000000).ToString("000000");
      check = n.Substring(0, 3) + " " + n.Substring(3);
      return Dg.SessionKey(z, "service link", both);
    } catch { return null; }
  }
  public static byte[] Commit(byte[] pub) { return SHA256.HashData(pub); }
  // Sent by the PC with the service once the user confirmed there: shows it holds the same key
  public static byte[] Proof(byte[] key, string id) { return Dg.SessionKey(key, "service paired", Encoding.UTF8.GetBytes(id ?? "")); }
  public void Dispose() { ec.Dispose(); }
}
