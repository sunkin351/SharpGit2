namespace SharpGit2.Managed;

/// <summary>
/// The message of a commit (see <see cref="GitCommit.Message"/>): a <see cref="string"/> when its bytes could be
/// decoded with the commit's encoding, otherwise the raw message bytes, exactly as stored.
/// </summary>
/// <remarks>
/// The message is decoded when the commit is parsed. It is decoded strictly: invalid bytes are never replaced, so the
/// message is either a faithful <see cref="string"/> or the original bytes. The bytes are kept when the commit's
/// encoding isn't available to this process (see
/// <see cref="System.Text.Encoding.RegisterProvider(System.Text.EncodingProvider)"/>) or the message isn't valid in
/// that encoding (often a commit without an <c>encoding</c> header, which means UTF-8, holding Latin-1 text).
/// </remarks>
public union GitCommitMessage(string, byte[]);
