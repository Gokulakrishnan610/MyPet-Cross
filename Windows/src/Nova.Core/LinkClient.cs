using System.Net.Sockets;
using Org.BouncyCastle.Tls;

namespace Nova.Core;

public static class LinkClient
{
    /// <summary>One request and one reply over a fresh TLS 1.3 connection, pinned to the paired certificate.</summary>
    public static Task<Reply> ExchangeAsync(Request request, string host, int port, Pairing pairing, CancellationToken cancel = default) =>
        Task.Run(() =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            using var socket = new TcpClient { ReceiveTimeout = 8000, SendTimeout = 8000, NoDelay = true };
            using var registration = timeout.Token.Register(() => { try { socket.Close(); } catch { } });
            try
            {
                socket.Connect(host, port);
                var protocol = new TlsClientProtocol(socket.GetStream());
                protocol.Connect(new NovaTls.Client(pairing.Fingerprint));
                var stream = protocol.Stream;
                Frames.WriteAsync(stream, request, timeout.Token).GetAwaiter().GetResult();
                var reply = Frames.ReadAsync<Reply>(stream, timeout.Token).GetAwaiter().GetResult();
                try { protocol.Close(); } catch { }
                return reply;
            }
            catch (LinkException) { throw; }
            catch (TlsFatalAlert) { throw new LinkException("This is not the computer from the pairing code."); }
            catch (Exception) when (timeout.IsCancellationRequested)
            {
                cancel.ThrowIfCancellationRequested();
                throw new LinkException("The computer did not respond. Check the pairing code and Wi-Fi.");
            }
            catch (Exception e) when (e is IOException or SocketException or TlsException)
            {
                throw new LinkException(e.Message);
            }
        }, cancel);
}
