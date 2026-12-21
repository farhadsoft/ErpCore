namespace ErpCore.Infrastructure.Email;

/// <summary>A rendered message: the same content as plain text and as HTML, with any documents attached.</summary>
public sealed record EmailMessage(
    string To,
    string Subject,
    string Text,
    string Html,
    IReadOnlyList<EmailAttachment>? Attachments = null);

/// <summary>One attached document. The bytes are the rendered file; the content type is what the receiver should open it as.</summary>
public sealed record EmailAttachment(string FileName, string ContentType, ReadOnlyMemory<byte> Content);
