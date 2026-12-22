using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace PeerDesk.Windows
{
    // One speculative *request*, never a speculative capture, Seal or second upload.
    // The worker owns this slot until it has drained both operations.
    internal sealed class CaptureRelayWindow
    {
        internal sealed class Lease
        {
            internal readonly Stopwatch Attempt;
            internal readonly CaptureProof Proof;
            internal readonly long ResponseMs;
            internal Lease(Stopwatch attempt, CaptureProof proof)
            {
                Attempt = attempt;
                Proof = proof;
                ResponseMs = attempt.ElapsedMilliseconds;
            }
        }

        private readonly Func<CancellationToken, Task<CaptureProof>> request;
        private Task<Lease> pending;
        private readonly CancellationTokenSource stop;

        internal CaptureRelayWindow(Func<CancellationToken, Task<CaptureProof>> request, CancellationToken ct)
        {
            this.request = request;
            stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        }

        private async Task<Lease> RequestAfter(Stopwatch previous, int interval)
        {
            var token = stop.Token;
            while (previous != null && previous.ElapsedMilliseconds < interval)
            {
                int delay = (int)Math.Max(1L, interval - previous.ElapsedMilliseconds);
                await Task.Delay(delay, token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            var attempt = Stopwatch.StartNew();
            var proof = await request(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return new Lease(attempt, proof);
        }

        internal async Task<Lease> TakeAsync(Stopwatch previous, int interval)
        {
            var next = pending;
            pending = null;
            var result = await (next ?? RequestAfter(previous, interval)).ConfigureAwait(false);
            stop.Token.ThrowIfCancellationRequested();
            return result;
        }

        // Never obscure the original upload exception with an error draining its lookahead.
        internal async Task UploadAsync(Task upload, Stopwatch previous, int interval, bool overlap)
        {
            if (overlap && !upload.IsCompleted && pending == null)
                pending = RequestAfter(previous, interval);
            await upload.ConfigureAwait(false);
        }

        internal async Task CloseAsync()
        {
            try
            {
                stop.Cancel();
                if (pending != null) await pending.ConfigureAwait(false);
            }
            catch (Exception) { /* the caller is already terminating this worker */ }
            finally { pending = null; stop.Dispose(); }
        }
    }
}
