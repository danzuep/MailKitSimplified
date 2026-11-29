using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using System;
using System.IO;
using System.IO.Abstractions;
using System.Net;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.ComponentModel.DataAnnotations;

namespace MailKitSimplified.Sender.Models
{
    public class EmailSenderOptions
    {
        public const string SectionName = "EmailSender";

        [Required]
        public string SmtpHost { get; set; }
        public ushort SmtpPort { get; set; } = 0;
        public SecureSocketOptions SocketOptions { get; set; } = SecureSocketOptions.Auto;
        public ICollection<SmtpCapability> CapabilitiesToRemove { get; set; } = new List<SmtpCapability>();
        public NetworkCredential SmtpCredential { get; set; } = null;
        public SaslMechanism AuthenticationMechanism { get; set; } = null;
        public Func<ISmtpClient, Task> CustomAuthenticationMethod { get; set; } = null;
        public string ProtocolLog { get; set; } = null;
        public bool ProtocolLogFileAppend { get; set; } = false;
        public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(1);
        public EmailWriterOptions EmailWriter { get; set; } = new EmailWriterOptions();

        // Constructor required for Configuration mapping.
        public EmailSenderOptions() { }

        public EmailSenderOptions(string smtpHost, NetworkCredential smtpCredential = null, ushort smtpPort = 0, string protocolLog = null, bool protocolLogFileAppend = false)
        {
            if (string.IsNullOrWhiteSpace(smtpHost))
                throw new ArgumentNullException(nameof(smtpHost));
            var hostParts = smtpPort == 0 ? smtpHost.Split(':') : Array.Empty<string>();
            if (hostParts.Length == 2 && ushort.TryParse(hostParts.LastOrDefault(), out smtpPort))
                smtpHost = hostParts.FirstOrDefault();
            if (smtpCredential != null && smtpCredential.UserName == null && smtpCredential.Password == null)
                smtpCredential = null;
            else if (smtpCredential != null && smtpCredential.UserName == null)
                smtpCredential.UserName = string.Empty;

            SmtpHost = smtpHost;
            SmtpPort = smtpPort;
            SmtpCredential = smtpCredential;
            ProtocolLog = protocolLog;
            ProtocolLogFileAppend = protocolLogFileAppend;
        }

        public Task<ISmtpClient> CreateSmtpClientAsync(CancellationToken cancellationToken) =>
            CreateSmtpClientAsync(null, cancellationToken);

        public async Task<ISmtpClient> CreateSmtpClientAsync(IProtocolLogger protocolLogger = null, CancellationToken cancellationToken = default)
        {
            var smtpClient = protocolLogger != null ? new SmtpClient(protocolLogger) : new SmtpClient();
            smtpClient.Timeout = (int)Timeout.TotalMilliseconds;
            await smtpClient.ConnectAsync(SmtpHost, SmtpPort, SocketOptions, cancellationToken).ConfigureAwait(false);
            foreach (var capability in CapabilitiesToRemove)
                smtpClient.Capabilities.Disable(capability);
            if (CustomAuthenticationMethod != null) // for XOAUTH2 and OAUTHBEARER
                await CustomAuthenticationMethod(smtpClient).ConfigureAwait(false);
            else if (AuthenticationMechanism != null)
                await smtpClient.AuthenticateAsync(AuthenticationMechanism).ConfigureAwait(false);
            else
            {
                var ntlm = smtpClient.AuthenticationMechanisms.Contains("NTLM") ?
                    new SaslMechanismNtlm(SmtpCredential) : null;
                if (ntlm?.Workstation != null)
                    await smtpClient.AuthenticateAsync(ntlm, cancellationToken).ConfigureAwait(false);
                else
                    await smtpClient.AuthenticateAsync(SmtpCredential, cancellationToken).ConfigureAwait(false);
            }
            return smtpClient;
        }

        public IProtocolLogger CreateProtocolLogger(IFileSystem fileSystem = null)
        {
            IProtocolLogger protocolLogger = null;
            if (ProtocolLog?.Equals("console", StringComparison.OrdinalIgnoreCase) ?? false)
            {
                protocolLogger = new ProtocolLogger(Console.OpenStandardError());
            }
            else if (!string.IsNullOrWhiteSpace(ProtocolLog))
            {
                bool isMockFileSystem = fileSystem != null &&
                    fileSystem.GetType().Name == "MockFileSystem";
                if (fileSystem == null)
                    fileSystem = new FileSystem();
                var directoryName = fileSystem.Path.GetDirectoryName(ProtocolLog);
                if (!string.IsNullOrWhiteSpace(directoryName))
                    fileSystem.Directory.CreateDirectory(directoryName);
                protocolLogger = isMockFileSystem ?
                    new ProtocolLogger(Stream.Null) :
                    new ProtocolLogger(ProtocolLog, ProtocolLogFileAppend);
            }
            return protocolLogger;
        }

        public EmailSenderOptions Copy() => MemberwiseClone() as EmailSenderOptions;

        public override string ToString() => SmtpHost;
    }
}
