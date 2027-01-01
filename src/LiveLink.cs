using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace Notes;

// A live note is one outbound or inbound connection, scoped to the lifetime
// of its window. No filesystem paths, commands or file requests on the wire.
internal sealed class LiveLink : IDisposable
{
    internal const int MaxChars = 256 * 1024;
    private const int MaxBytes = MaxChars * 12 + 1024;
    internal record Message(string Kind, string Text = "", int Caret = 0, string Base = "", string? Name = null, bool External = false);

    private readonly CancellationTokenSource lifetime = new();
    private TcpListener? listener;
    private TcpClient? peer;
    private SslStream? stream;
    private X509Certificate2? certificate;
    private byte[]? ticket;
    private readonly SemaphoreSlim writer = new(1);
    private static bool Local(IPAddress address)
    {
        if (address.AddressFamily!=AddressFamily.InterNetwork) return false;
        var a = address.GetAddressBytes();
        return a[0]==10 || (a[0]==192 && a[1]==168) || (a[0]==172 && a[1] is >=16 and <=31)
            || (a[0]==100 && a[1] is >=64 and <=127) || address.Equals(IPAddress.Loopback);
    }

    internal static IPAddress[] Interfaces() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n=>n.OperationalStatus==OperationalStatus.Up && n.NetworkInterfaceType!=NetworkInterfaceType.Loopback)
        .SelectMany(n=>n.GetIPProperties().UnicastAddresses)
        .Select(u=>u.Address).Where(Local).Distinct().ToArray();

    internal string Listen(IPAddress address)
    {
        if (!Local(address)) throw new IOException("Choose a private network.");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest("CN=ContextLeaf",key,HashAlgorithmName.SHA256);
        using var generated = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddDays(1));
        // Schannel needs a user key handle. It is released with the certificate.
        certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pkcs12),null,X509KeyStorageFlags.UserKeySet);
        ticket = RandomNumberGenerator.GetBytes(24);
        listener = new TcpListener(address,0);
        listener.Start(2);
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        return $"leaf1:{address}:{port}:{certificate.GetCertHashString(HashAlgorithmName.SHA256)}:{Convert.ToHexString(ticket)}";
    }

    internal async Task Accept()
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        wait.CancelAfter(TimeSpan.FromMinutes(10));
        while (true)
        {
            var incoming = await listener!.AcceptTcpClientAsync(wait.Token);
            try
            {
                if (incoming.Client.RemoteEndPoint is not IPEndPoint ip || !Local(ip.Address))
                    throw new AuthenticationException();
                incoming.NoDelay = true;
                using var handshake = CancellationTokenSource.CreateLinkedTokenSource(wait.Token);
                handshake.CancelAfter(TimeSpan.FromSeconds(8));
                var tls = new SslStream(incoming.GetStream());
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions {
                    ServerCertificate=certificate, AllowRenegotiation=false },handshake.Token);
                byte[] received = new byte[ticket!.Length];
                await tls.ReadExactlyAsync(received,handshake.Token);
                if (!CryptographicOperations.FixedTimeEquals(received,ticket)) throw new AuthenticationException();
                handshake.Token.ThrowIfCancellationRequested();
                peer=incoming;
                stream=tls;
                listener.Stop();
                return;
            }
            catch (Exception ex) when (ex is IOException or AuthenticationException or SocketException or OperationCanceledException)
            {
                incoming.Dispose();
                wait.Token.ThrowIfCancellationRequested();
            }
        }
    }

    internal async Task Connect(string invite)
    {
        var parts = invite.Trim().Split(':');
        if (parts.Length!=5 || parts[0]!="leaf1" || !IPAddress.TryParse(parts[1],out var ip) || !Local(ip)
            || ip.ToString()!=parts[1] || !int.TryParse(parts[2],out int port) || port is <1024 or >65535
            || parts[3].Length!=64 || parts[4].Length!=48 || !parts[3].All(Uri.IsHexDigit) || !parts[4].All(Uri.IsHexDigit))
            throw new FormatException("Paste a complete ContextLeaf invite.");
        using var connect = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        connect.CancelAfter(TimeSpan.FromSeconds(12));
        peer = new TcpClient(AddressFamily.InterNetwork) { NoDelay=true };
        await peer.ConnectAsync(ip,port,connect.Token);
        stream = new SslStream(peer.GetStream(),false,(_,cert,_,_) =>
            cert!=null && cert.GetCertHashString(HashAlgorithmName.SHA256)==parts[3]);
        await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions {
            TargetHost="ContextLeaf", AllowRenegotiation=false },connect.Token);
        await stream.WriteAsync(Convert.FromHexString(parts[4]),connect.Token);
    }

    private static void Validate(Message message)
    {
        if (message.Text==null || message.Base==null || message.Name?.Length>24 || message.Text.Length>MaxChars || message.Base.Length>MaxChars ||
            message.Caret is <0 or >MaxChars || message.Text.Contains('\0') || message.Base.Contains('\0'))
            throw new InvalidDataException("Invalid live note or size limit exceeded.");
    }

    internal async Task Send(Message message)
    {
        Validate(message);
        var body=JsonSerializer.SerializeToUtf8Bytes(message);
        var header=new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header,body.Length);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        await writer.WaitAsync(timeout.Token);
        try
        {
            await stream!.WriteAsync(header,timeout.Token);
            await stream.WriteAsync(body,timeout.Token);
        }
        finally { writer.Release(); }
    }

    internal async Task<Message> Read()
    {
        var header=new byte[4];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await stream!.ReadExactlyAsync(header,timeout.Token);
        int length=BinaryPrimitives.ReadInt32BigEndian(header);
        if(length is <1 or >MaxBytes) throw new InvalidDataException();
        byte[] bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes,timeout.Token);
        var message = JsonSerializer.Deserialize<Message>(bytes) ?? throw new InvalidDataException();
        Validate(message);
        return message;
    }

    public void Dispose()
    {
        if(lifetime.IsCancellationRequested) return;
        lifetime.Cancel();
        listener?.Stop();
        stream?.Dispose();
        peer?.Dispose();
        certificate?.Dispose();
        if(ticket!=null) CryptographicOperations.ZeroMemory(ticket);
    }
}
