using MimeKit;
using MimeKit.Text;
using MailKit;
using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace MailKitSimplified.Receiver.Extensions
{
    [ExcludeFromCodeCoverage]
    public static class MessageSummaryExtensions
    {
        internal static readonly string RE = "RE: ";
        internal static readonly string FW = "FW: ";

        /// <summary>
        /// Get a MimeMessage forward from an IMessageSummary original.
        /// </summary>
        /// <param name="original">IMessageSummary original to forward.</param>
        /// <param name="mailFolder">Folder containing the original message.</param>
        /// <param name="message">Forward message text/html body.</param>
        /// <param name="includeMessageId">Whether to quote the Message-ID or not.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>MimeMessage forward ready for From and To addresses.</returns>
        public static async Task<MimeMessage> GetForwardMessageAsync(this IMessageSummary original, IMailFolder mailFolder, string message, bool includeMessageId = false, CancellationToken cancellationToken = default) =>
            await original.GetMimeMessageResponseAsync(mailFolder, FW, message, includeAttachments: true, includeMessageId: includeMessageId, cancellationToken: cancellationToken);

        /// <summary>
        /// Get a MimeMessage reply from an IMessageSummary original.
        /// </summary>
        /// <param name="original">IMessageSummary original to reply to.</param>
        /// <param name="mailFolder">Folder containing the original message.</param>
        /// <param name="message">Reply message text/html body.</param>
        /// <param name="addRecipients">Whether to reply to sender or not.</param>
        /// <param name="replyToAll">Whether to reply to all original recipients or not.</param>
        /// <param name="includeMessageId">Whether to quote the Message-ID or not.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>MimeMessage reply ready for From (and To) addresses.</returns>
        public static async Task<MimeMessage> GetReplyMessageAsync(this IMessageSummary original, IMailFolder mailFolder, string message, bool addRecipients = true, bool replyToAll = false, bool includeMessageId = false, CancellationToken cancellationToken = default)
        {
            var mimeMessage = await original.GetMimeMessageResponseAsync(mailFolder, RE, message, includeAttachments: false, includeMessageId: includeMessageId, cancellationToken: cancellationToken);
            if (addRecipients)
                mimeMessage.To.AddRange(original.BuildReplyAddresses(replyToAll));
            return mimeMessage;
        }

        internal static async Task<MimeMessage> GetMimeMessageResponseAsync(this IMessageSummary original, IMailFolder mailFolder, string subjectPrefix = "", string bodyPrefix = "", bool includeAttachments = true, bool includeEmbedded = true, bool includeMessageId = false, bool setHtml = true, CancellationToken cancellationToken = default)
        {
            if (original == null)
                throw new ArgumentNullException(nameof(original));
            if (original.Envelope == null)
                throw new ArgumentException($"{nameof(IMessageSummary)}.{nameof(IMessageSummary.Envelope)} is null.");

            // Set the subject with prefix check
            var mimeMessage = new MimeMessage
            {
                Subject = GetPrefixedSubject(original.Envelope.Subject, subjectPrefix)
            };

            // Construct the In-Reply-To and References headers
            mimeMessage.AddMessageIdReferences(original);

            // Quote the original message text with optional linked resources and attachments
            mimeMessage.Body = await original.BuildMessageBodyAsync(mailFolder, bodyPrefix, includeAttachments, includeEmbedded, includeMessageId, setHtml, cancellationToken).ConfigureAwait(false);

            return mimeMessage;
        }

        internal static string GetPrefixedSubject(string originalSubject, string prefix = "")
        {
            string subject = originalSubject ?? string.Empty;
            if (!string.IsNullOrEmpty(prefix) && !subject.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                subject = $"{prefix}{originalSubject}";
            return subject;
        }

        internal static InternetAddressList BuildReplyAddresses(this IMessageSummary original, bool replyToAll = false)
        {
            var to = new InternetAddressList();

            if (original.Envelope.ReplyTo.Count > 0)
                to.AddRange(original.Envelope.ReplyTo);
            else if (original.Envelope.From.Count > 0)
                to.AddRange(original.Envelope.From);
            else if (original.Envelope.Sender != null)
                to.AddRange(original.Envelope.Sender);

            if (replyToAll)
            {
                to.AddRange(original.Envelope.To);
                to.AddRange(original.Envelope.Cc);
            }

            return to;
        }

        internal static void AddMessageIdReferences(this MimeMessage mimeMessage, IMessageSummary original)
        {
            if (!string.IsNullOrEmpty(original?.Envelope?.MessageId))
            {
                mimeMessage.InReplyTo = original.Envelope.MessageId;
                if (original.References != null)
                    foreach (var id in original.References)
                        mimeMessage.References.Add(id);
                mimeMessage.References.Add(original.Envelope.MessageId);
            }
        }

        public static MimeEntity BuildMultipart(this MimeEntity mimeBody, IEnumerable<MimeEntity> mimeEntities)
        {
            if (mimeEntities == null)
                return mimeBody;

            var multipart = new Multipart();
            if (mimeBody != null)
                multipart.Add(mimeBody);
            foreach (var mimeEntity in mimeEntities.Where(m => m != null))
                multipart.Add(mimeEntity);

            return multipart;
        }

        internal static async Task<MimeEntity> BuildMessageBodyAsync(this IMessageSummary original, IMailFolder mailFolder, string prependText = "", bool includeAttachments = true, bool includeEmbedded = true, bool includeMessageId = false, bool setHtml = true, CancellationToken cancellationToken = default)
        {
            if (original == null)
                return new TextPart();
            if (mailFolder == null)
                throw new ArgumentNullException(nameof(mailFolder));

            bool peekFolder = !mailFolder.IsOpen;
            if (peekFolder)
                await mailFolder.OpenAsync(FolderAccess.ReadOnly, cancellationToken);
            bool isHtml = setHtml || original.HtmlBody != null;
            var bodyText = await original.GetBodyTextAsync(mailFolder, cancellationToken).ConfigureAwait(false);
            var replyText = original.QuoteForReply(bodyText, prependText, includeMessageId, cancellationToken);
            var format = isHtml ? TextFormat.Html : TextFormat.Plain;
            var textPart = new TextPart(format) { Text = replyText };
            var mimeAttachments = await original.GetAttachmentsAsync(mailFolder, includeEmbedded, includeAttachments, cancellationToken).ConfigureAwait(false);
            var multipartMimeBody = textPart.BuildMultipart(mimeAttachments);
            if (peekFolder)
                await mailFolder.CloseAsync(false, cancellationToken);

            return multipartMimeBody;
        }

        public static IEnumerable<string> GetNames(this IEnumerable<BodyPartBasic> mimeEntities) =>
            mimeEntities?.Select(a => a?.FileName ?? string.Empty) ?? Array.Empty<string>();

        /// <summary>
        /// Quote the original message and add a new message above it.
        /// var bodyText = await original.GetBodyTextAsync();
        /// </summary>
        /// <param name="original"><see cref="IMessageSummary"/> to quote.</param>
        /// <param name="bodyText">TextPart of the message body.</param>
        /// <param name="message">New message to add above it.</param>
        /// <param name="includeMessageId">Include Message-ID.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Quoted message text.</returns>
        /// <exception cref="ArgumentNullException"></exception>
        internal static string QuoteForReply(this IMessageSummary original, string bodyText, string message, bool includeMessageId = false, CancellationToken cancellationToken = default)
        {
            if (original == null)
                throw new ArgumentNullException(nameof(original));
            cancellationToken.ThrowIfCancellationRequested();

            var stringBuilder = new StringBuilder();
            if (original.HtmlBody == null)
            {
                stringBuilder.AppendLine(message ?? string.Empty);
                stringBuilder.AppendLine();
                stringBuilder.AppendLine("---------- Original Message ----------");
                if (includeMessageId)
                    stringBuilder.AppendLine($"> Message ID: {original.Envelope.MessageId}");
                stringBuilder.AppendLine($"> Sent: {original.Envelope.Date}");
                stringBuilder.AppendLine($"> From: {original.Envelope.From}");
                stringBuilder.AppendLine($"> To: {original.Envelope.To}");
                if (original.Envelope.Cc.Count > 0)
                    stringBuilder.AppendLine($"> Cc: {original.Envelope.Cc}");
                stringBuilder.AppendLine($"> Subject: {original.Envelope.Subject}");
                var attachmentCount = original.Attachments?.Count() ?? 0;
                if (attachmentCount > 0)
                {
                    var pluraliser = attachmentCount == 1 ? "" : "s";
                    var attachmentNames = original.Attachments.GetNames().ToEnumeratedString("', '");
                    stringBuilder.AppendLine($"> {attachmentCount} Attachment{pluraliser}: '{attachmentNames}'");
                }
                stringBuilder.AppendLine("> ");
                if (!string.IsNullOrEmpty(bodyText))
                {
                    string nextLine;
                    using (var reader = new StringReader(bodyText))
                    {
                        while ((nextLine = reader.ReadLine()) != null)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            stringBuilder.Append("> ");
                            stringBuilder.AppendLine(nextLine);
                        }
                    }
                    stringBuilder.AppendLine();
                }
            }
            else
            {
                string GetHtml(InternetAddressList contacts) =>
                    contacts.Mailboxes.Select(a => $"\"{a.Name}\" &lt;{a.Address}&gt;")
                    .ToEnumeratedString("; ");
                stringBuilder.AppendLine("<div>");
                stringBuilder.AppendLine(message ?? string.Empty);
                stringBuilder.AppendLine("</div><br /><blockquote><hr /><div>");
                if (includeMessageId)
                    stringBuilder.AppendLine($"<b>Message ID:</b> {original.Envelope.MessageId}<br />");
                stringBuilder.AppendLine($"<b>Sent:</b> {original.Envelope.Date}<br />");
                stringBuilder.AppendLine($"<b>From:</b> {GetHtml(original.Envelope.From)}<br />");
                stringBuilder.AppendLine($"<b>To:</b> {GetHtml(original.Envelope.To)}<br />");
                if (original.Envelope.Cc.Count > 0)
                    stringBuilder.AppendLine($"<b>Cc:</b> {GetHtml(original.Envelope.Cc)}<br />");
                stringBuilder.AppendLine($"<b>Subject:</b> {original.Envelope.Subject}<br />");
                var attachmentCount = original.Attachments?.Count() ?? 0;
                if (attachmentCount > 0)
                {
                    var pluraliser = attachmentCount == 1 ? "" : "s";
                    var attachmentNames = original.Attachments.GetNames().ToEnumeratedString("', '");
                    stringBuilder.AppendLine($"<b>{attachmentCount} Attachment{pluraliser}:</b> '{attachmentNames}'<br />");
                }
                stringBuilder.AppendLine("</div><br />");
                stringBuilder.AppendLine(bodyText ?? string.Empty);
                stringBuilder.AppendLine("</blockquote>");
            }
            var result = stringBuilder.ToString();
            return result;
        }

        /// <inheritdoc cref="IMailFolder.GetMessageAsync"/>
        /// <exception cref="NotSupportedException">Thrown if IMailFolder is reused.</exception>
        public static async Task<MimeMessage> GetMimeMessageAsync(this IMessageSummary original, IMailFolder mailFolder, CancellationToken cancellationToken = default, ITransferProgress progress = null)
        {
            if (original == null || mailFolder == null)
                return new MimeMessage();

            bool peekFolder = !mailFolder.IsOpen;
            if (peekFolder)
                await mailFolder.OpenAsync(FolderAccess.ReadOnly, cancellationToken);
            var mimeMessage = await mailFolder.GetMessageAsync(original.UniqueId, cancellationToken, progress).ConfigureAwait(false);
            if (peekFolder)
                await mailFolder.CloseAsync(false, cancellationToken);

            return mimeMessage;
        }

        public static async Task<MimeMessage> GetMimeMessageEnvelopeBodyAsync(this IMessageSummary messageSummary, IMailFolder mailFolder, CancellationToken cancellationToken = default, bool includeAttachments = false, bool includeEmbedded = false)
        {
            var mimeMessage = new MimeMessage();
            if (messageSummary == null || mailFolder == null)
                return mimeMessage;

            // Add message Envelope parts
            if (messageSummary.Envelope != null)
            {
                mimeMessage.Subject = messageSummary.Envelope.Subject;
                mimeMessage.From.AddRange(messageSummary.Envelope.From);
                if (messageSummary.Envelope.Sender.Mailboxes.FirstOrDefault() is MailboxAddress sender)
                    mimeMessage.Sender = sender;
                mimeMessage.ReplyTo.AddRange(messageSummary.Envelope.ReplyTo);
                mimeMessage.To.AddRange(messageSummary.Envelope.To);
                mimeMessage.Cc.AddRange(messageSummary.Envelope.Cc);
                mimeMessage.Bcc.AddRange(messageSummary.Envelope.Bcc);
                mimeMessage.MessageId = messageSummary.Envelope.MessageId;
                if (messageSummary.Envelope.Date.HasValue)
                    mimeMessage.Date = messageSummary.Envelope.Date.Value;
            }

            // Add message References
            if (messageSummary.References != null)
                mimeMessage.References.AddRange(messageSummary.References);

            // Add message TextBody and HtmlBody parts
            bool peekFolder = !mailFolder.IsOpen;
            if (peekFolder || mailFolder.Access == FolderAccess.None)
                _ = await mailFolder.OpenAsync(FolderAccess.ReadOnly, cancellationToken).ConfigureAwait(false);

            MimeEntity textEntity = null;
            if (messageSummary.HtmlBody is BodyPartText htmlBody)
                textEntity = await mailFolder.GetBodyPartAsync(messageSummary.UniqueId, htmlBody, cancellationToken);
            else if (messageSummary.TextBody is BodyPartText textBody)
                textEntity = await mailFolder.GetBodyPartAsync(messageSummary.UniqueId, textBody, cancellationToken);

            if (textEntity is TextPart bodyText)
            {
                if (!includeAttachments)
                {
                    mimeMessage.Body = bodyText;
                }
                else
                {
                    var mimeAttachments = await messageSummary.GetAttachmentsAsync(mailFolder, includeEmbedded, includeAttachments, cancellationToken).ConfigureAwait(false);
                    mimeMessage.Body = bodyText.BuildMultipart(mimeAttachments);
                }
            }

            if (peekFolder)
                await mailFolder.CloseAsync(expunge: false, cancellationToken).ConfigureAwait(false);

            return mimeMessage;
        }

        /// <summary>
        /// Downloads the text/html part of the body if it exists, otherwise downloads the text/plain part.
        /// </summary>
        /// <param name="messageSummary"><see cref="IMessageSummary"/> body to download.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns><see cref="TextPart"/> of the message body <see cref="MimeEntity"/>.</returns>
        public static async Task<string> GetBodyTextAsync(this IMessageSummary messageSummary, IMailFolder mailFolder, CancellationToken cancellationToken = default)
        {
            if (messageSummary == null)
                return string.Empty;
            if (mailFolder == null)
                throw new ArgumentNullException(nameof(mailFolder));
            MimeEntity textEntity = null;
            bool peekFolder = !mailFolder.IsOpen;
            if (peekFolder)
                await mailFolder.OpenAsync(FolderAccess.ReadOnly, cancellationToken);
            if (messageSummary?.HtmlBody != null)
                textEntity = await mailFolder.GetBodyPartAsync(messageSummary.UniqueId, messageSummary.HtmlBody, cancellationToken);
            else if (messageSummary?.TextBody != null)
                textEntity = await mailFolder.GetBodyPartAsync(messageSummary.UniqueId, messageSummary.TextBody, cancellationToken);
            if (peekFolder)
                await mailFolder.CloseAsync(false, cancellationToken);
            var bodyText = (textEntity as TextPart)?.Text;
            return bodyText ?? string.Empty;
        }

        /// <summary>
        /// Downloads detials for all attachments linked to this message.
        /// </summary>
        /// <param name="messageSummary"><see cref="IMessageSummary"/> attachments to download.</param>
        /// <param name="includeAttachments">Only download attachments.</param>
        /// <param name="includeEmbedded">Only download non-text media type filter.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Message body parts filtered down to just the attachments.</returns>
        public static async Task<IList<MimeEntity>> GetAttachmentsAsync(this IMessageSummary messageSummary, IMailFolder mailFolder, bool includeEmbedded = true, bool includeAttachments = false, CancellationToken cancellationToken = default)
        {
            IList<MimeEntity> mimeAttachments = null;
            if (mailFolder == null)
                throw new ArgumentNullException(nameof(mailFolder));
            if (messageSummary?.Body is BodyPartMultipart multipart && (includeEmbedded || includeAttachments))
            {
                var attachments = multipart.BodyParts.OfType<BodyPartBasic>().Where(a => (includeAttachments && a.IsAttachment) ||
                    (includeEmbedded && !a.IsAttachment && !a.ContentType.MediaType.ToLower().Contains("text")));
                if (attachments.Any())
                {
                    bool peekFolder = !mailFolder.IsOpen;
                    if (peekFolder)
                        await mailFolder.OpenAsync(FolderAccess.ReadOnly, cancellationToken);
                    mimeAttachments = new List<MimeEntity>();
                    foreach (var attachment in attachments)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var mimeEntity = await mailFolder.GetBodyPartAsync(messageSummary.UniqueId, attachment, cancellationToken).ConfigureAwait(false);
                        mimeAttachments.Add(mimeEntity);
                    }
                    if (peekFolder)
                        await mailFolder.CloseAsync(false, cancellationToken);
                }
            }
            return mimeAttachments;
        }

        /// <summary>
        /// Add flags with checks to make sure the folder is open and writeable.
        /// If there's a delete flag then it calls the Expunge method.
        /// </summary>
        /// <param name="messageSummary"><see cref="IMessageSummary"/> body to download.</param>
        /// <param name="messageFlags"><see cref="MessageFlags"/> to add.</param>
        /// <param name="silent">Does not emit an <see cref="IMailFolder.MessageFlagsChanged"/> event if set.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        public static async Task AddFlagsAsync(this IMessageSummary messageSummary, IMailFolder mailFolder, MessageFlags messageFlags, bool silent = true, CancellationToken cancellationToken = default)
        {
            if (messageSummary == null)
                throw new ArgumentNullException(nameof(messageSummary));
            if (mailFolder == null)
                throw new ArgumentNullException(nameof(mailFolder));
            bool peekFolder = !mailFolder.IsOpen;
            if (peekFolder || mailFolder.Access != FolderAccess.ReadWrite)
                _ = await mailFolder.OpenAsync(FolderAccess.ReadWrite, cancellationToken).ConfigureAwait(false);
            if (!messageSummary.Flags.HasValue || !messageSummary.Flags.Value.HasFlag(messageFlags))
                await mailFolder.AddFlagsAsync(messageSummary.UniqueId, messageFlags, silent, cancellationToken).ConfigureAwait(false);
            bool delete = messageFlags.HasFlag(MessageFlags.Deleted);
            if (peekFolder)
                await mailFolder.CloseAsync(delete, cancellationToken).ConfigureAwait(false);
            else if (delete)
                await mailFolder.ExpungeAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Move the message to the specified folder.
        /// Warning: Do not use this method with the MailFolderMonitor.
        /// If the message is from a folder that is still being monitored,
        /// then accessing that folder here is likely to conflict with the monitoring.
        /// </summary>
        /// <param name="messageSummary"><see cref="IMessageSummary"/> body to download.</param>
        /// <param name="destination">Destination mail folder.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns><see cref="UniqueId"/> in the <see cref="IMailFolder"/> destination, or null.</returns>
        [Obsolete("This causes issues when used with MailFolderMonitor. Use MailFolderClient.MoveToAsync instead.")]
        public static async Task<UniqueId?> MoveToAsync(this IMessageSummary messageSummary, IMailFolder sourceFolder, IMailFolder destination, CancellationToken cancellationToken = default)
        {
            UniqueId? resultUid = null;
            if (messageSummary.UniqueId.IsValid && sourceFolder != null && destination != null)
            {
                bool peekSourceFolder = !sourceFolder.IsOpen;
                if (peekSourceFolder || sourceFolder.Access != FolderAccess.ReadWrite)
                    _ = await sourceFolder.OpenAsync(FolderAccess.ReadWrite, cancellationToken).ConfigureAwait(false);
                resultUid = await sourceFolder.MoveToAsync(messageSummary.UniqueId, destination, CancellationToken.None).ConfigureAwait(false);
                if (peekSourceFolder)
                    await sourceFolder.CloseAsync(expunge: false, cancellationToken).ConfigureAwait(false);
            }
            return resultUid;
        }
    }
}
