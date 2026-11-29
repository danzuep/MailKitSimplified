# MailKit and MimeKit 5 migration

MailKitSimplified now targets MailKit 5.0.0 and MimeKit 5.0.0. The retained library targets are
`netstandard2.0` and `net10.0`.

## Caller changes

- Configure disabled protocol capabilities with typed collections:
  - `EmailReceiverOptions.CapabilitiesToRemove` and `ImapReceiver.RemoveCapabilities` use
    `ICollection<ImapCapability>`.
  - `EmailSenderOptions.CapabilitiesToRemove` and `SmtpSender.RemoveCapabilities` use
    `ICollection<SmtpCapability>`.
- Summary operations no longer read `IMessageSummary.Folder`. Pass the source `IMailFolder` to
  the summary extension methods, `MailFolderClient` move/copy overloads, `IImapReceiver.MoveToSentAsync`,
  and `MimeMessageReader.CreateAsync`.
- Monitor callbacks can use `IMailFolderMonitor.FetchFolder` when a summary originated from the
  monitor.
- Tests and custom transports that mock MailKit sending must mock the request-based
  `Send(ISendRequest, ...)` or `SendAsync(ISendRequest, ...)` members, not the convenience extension
  methods. `SendResult.ResponseText` replaces the former string send result.

## Behavior and framework notes

- IMAP compression remains enabled automatically where available. MailKit 5 only exposes the
  compression operation for .NET 8 and later, so `netstandard2.0` callers do not request compression.
- MimeKit's `MimeKit` package remains referenced, so the cryptography implementation is available. The
  library does not itself use S/MIME, PGP/MIME, DKIM, or ARC. Applications that parse or create those
  entities must initialize `MimeKit.Cryptography.CryptographyModule` during startup and register the
  desired `CryptographyContext`; MimeKit 5 no longer registers a default S/MIME context.
- TNEF attachment names now come from MimeKit 5's spec-driven conversion. The conversion may preserve
  MIME skeleton structure and report or represent OLE/inline content differently from MimeKit 4.
- Mime-message cloning maps the previous `persistent` behavior to `MimeContentStorage`: `Source` for
  persistent copies and `Memory` otherwise. The source stream must remain valid for a persistent copy.
- SMTP responses now retain CRLF line boundaries. The repository does not split or parse these
  responses and does not depend on exact protocol exception text.
- Existing `ServiceNotAuthenticatedException` catches remain valid because the new SMTP-specific
  authentication exception derives from it.
- No repository logic persists parsed `Envelope` values or matches MailKit telemetry values. External
  envelope caches created by MailKit 4 may need rebuilding, and dashboards should be reviewed for
  MailKit 5's more specific `error.type` telemetry values.
- `SMTPUTF8` sending now validates internationalized addresses before commands are sent. Callers that
  accept such addresses should handle `SmtpUtf8AddressException`/`ArgumentException` if invalid input
  is possible.

