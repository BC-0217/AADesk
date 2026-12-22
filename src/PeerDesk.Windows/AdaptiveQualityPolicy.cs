using System;

namespace PeerDesk.Windows
{
    internal enum ScreenDecision { Holding, Fixed, Still, Recovery, UploadPressure, EncodePressure, PayloadPressure, CombinedPressure, Oversize, Expired }
    internal enum QualityMode { Auto = 0, Sharp = 1, Fast = 2 }

    internal sealed class QualitySnapshot
    {
        internal readonly int JpegQuality, MaxWidth, MaxHeight, IntervalMs, Level;
        internal QualitySnapshot(int quality, int width, int height, int interval, int level)
        { JpegQuality = quality; MaxWidth = width; MaxHeight = height; IntervalMs = interval; Level = level; }
    }

    // Full frames only. This never grants capture/input authority or changes the negotiated wire bounds.
    // Samples must belong to this live session; create a new instance when its epoch changes.
    internal sealed class AdaptiveQualityPolicy
    {
        private readonly object sync = new object();
        private QualityMode mode;
        private int level = 1, badSamples, goodSamples, spareCycles, saturatedCycles;
        private double encodeAverage, rttAverage, bytesAverage, ageAverage;
        private double cycleLoad;
        private bool sampled;
        internal AdaptiveQualityPolicy(QualityMode initialMode = QualityMode.Auto) { SetMode(initialMode); }
        internal void SetMode(QualityMode value)
        {
            if (!Enum.IsDefined(typeof(QualityMode), value)) throw new ArgumentOutOfRangeException("value");
            lock (sync) { mode = value; level = 1; ResetSamples(); }
        }
        private void ResetSamples()
        { spareCycles = saturatedCycles = badSamples = goodSamples = 0; sampled = false; cycleLoad = 0; encodeAverage = rttAverage = bytesAverage = ageAverage = 0; }
        internal QualityMode Mode { get { lock (sync) return mode; } }
        internal QualitySnapshot Snapshot()
        {
            lock (sync)
            {
                int selected = mode == QualityMode.Sharp ? 0 : mode == QualityMode.Fast ? 3 : level;
                switch (selected)
                {
                    case 0: return new QualitySnapshot(85, 1920, 1080, 50, 0);
                    case 1: return new QualitySnapshot(70, 1600, 900, 50, 1);
                    case 2: return new QualitySnapshot(55, 1280, 720, 66, 2);
                    default: return new QualitySnapshot(40, 960, 540, 100, 3);
                }
            }
        }
        // A dropped expired frame still provides load feedback, never capture authority.
        internal void ObserveExpiredFrame() { Downshift(); }
        internal void ObserveOversize() { Downshift(); }
        private void Downshift()
        {
            lock (sync)
            {
                if (mode != QualityMode.Auto) return;
                level = Math.Min(3, level + 1);
                ResetSamples();
            }
        }
        internal void Observe(double encodeMs, double roundTripMs, int frameBytes, double queueAgeMs)
        {
            ObserveCore(encodeMs, roundTripMs, frameBytes, queueAgeMs, 0);
        }
        // Strict capture is serial: lease + capture/encode + upload. Exclude pacing sleep.
        internal void ObserveCaptureCycle(double encodeMs, double uploadMs, int bytes, double cycleMs, int intervalMs)
        {
            Validate(cycleMs, 60000, "cycleMs");
            if (intervalMs <= 0) throw new ArgumentOutOfRangeException("intervalMs");
            ObserveCore(encodeMs, uploadMs, bytes, 0, cycleMs / intervalMs);
        }
        // The time already spent waiting for authority or copying/scaling the desktop does
        // not measure compressor or network pressure. Never trade text quality for fixed RTT.
        internal ScreenDecision ObserveScreenCycle(double encodeMs,double uploadMs,int bytes,int intervalMs)
        {
            Validate(encodeMs,60000,"encodeMs");Validate(uploadMs,60000,"uploadMs");
            if(intervalMs<=0||bytes<1||bytes>524288)throw new ArgumentOutOfRangeException();
            lock(sync){
                if(mode!=QualityMode.Auto)return ScreenDecision.Fixed;
                int before=level;
                // Allow up to a 100 ms service budget for clarity before reducing resolution.
                // The pacing loop still enforces the negotiated floor, including direct 34 ms.
                ObserveCore(encodeMs,uploadMs,bytes,0,(encodeMs+uploadMs)/Math.Max(100,intervalMs));
                if(level==before)return ScreenDecision.Holding;
                if(level<before)return ScreenDecision.Recovery;
                if(bytes>400000)return ScreenDecision.PayloadPressure;
                if(encodeMs>55)return ScreenDecision.EncodePressure;
                if(uploadMs>180)return ScreenDecision.UploadPressure;
                return ScreenDecision.CombinedPressure;
            }
        }
        private void ObserveCore(double encodeMs, double roundTripMs, int frameBytes, double queueAgeMs, double load)
        {
            Validate(encodeMs, 60000, "encodeMs");
            Validate(roundTripMs, 60000, "roundTripMs");
            Validate(queueAgeMs, 60000, "queueAgeMs");
            if (frameBytes < 1 || frameBytes > 524288) throw new ArgumentOutOfRangeException("frameBytes");
            lock (sync)
            {
                if (mode != QualityMode.Auto) return;
                cycleLoad = sampled ? cycleLoad + 0.25 * (load - cycleLoad) : load;
                if (!sampled)
                { encodeAverage = encodeMs; rttAverage = roundTripMs; bytesAverage = frameBytes; ageAverage = queueAgeMs; sampled = true; }
                else
                {
                    const double a = 0.25;
                    encodeAverage += a * (encodeMs - encodeAverage);
                    rttAverage += a * (roundTripMs - rttAverage);
                    bytesAverage += a * (frameBytes - bytesAverage);
                    ageAverage += a * (queueAgeMs - ageAverage);
                }
                // Avoid chasing fixed network latency with successively blurrier tiny frames.
                bool cyclePressure = cycleLoad > 1.25 && (bytesAverage > 96000 || encodeAverage > 25);
                bool overloaded = cyclePressure || encodeAverage > 55 || rttAverage > 180 || ageAverage > 100 || bytesAverage > 400000;
                bool healthy = cycleLoad <= 1.0 && encodeAverage < 25 && rttAverage < 90 && ageAverage < 25 && bytesAverage < 180000;
                // Only accelerate on consecutive measured cycles, never on a latency spike alone.
                spareCycles = healthy && load > 0 && load <= 0.60 && frameBytes < 96000 && encodeMs < 20
                    ? spareCycles + 1 : 0;
                saturatedCycles = overloaded && load >= 1.75 && (frameBytes > 180000 || encodeMs > 45)
                    ? saturatedCycles + 1 : 0;
                if (overloaded)
                {
                    goodSamples = 0;
                    if (++badSamples >= 3 || saturatedCycles >= 2) { if (level < 3) level++; ResetSamples(); }
                }
                else if (healthy)
                {
                    badSamples = 0;
                    if (++goodSamples >= 30 || spareCycles >= 12) { if (level > 0) level--; ResetSamples(); }
                }
                else { badSamples = goodSamples = 0; }
            }
        }
        private static void Validate(double value, double max, string name)
        { if (Double.IsNaN(value) || Double.IsInfinity(value) || value < 0 || value > max) throw new ArgumentOutOfRangeException(name); }
    }
}
