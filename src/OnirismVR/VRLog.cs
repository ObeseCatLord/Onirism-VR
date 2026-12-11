using System.Collections.Concurrent;
using System.Threading;

namespace OnirismVR
{
    /// <summary>Thread-safe logging: messages from the render thread are queued and flushed on the main thread.</summary>
    public static class VRLog
    {
        static int _mainThread;
        static readonly ConcurrentQueue<(int lvl, string msg)> _queue = new ConcurrentQueue<(int, string)>();

        public static void Init() => _mainThread = Thread.CurrentThread.ManagedThreadId;
        static bool OnMain => Thread.CurrentThread.ManagedThreadId == _mainThread;

        public static void Info(string m) { if (OnMain) Plugin.Log.LogInfo(m); else _queue.Enqueue((0, m)); }
        public static void Warn(string m) { if (OnMain) Plugin.Log.LogWarning(m); else _queue.Enqueue((1, m)); }
        public static void Error(string m) { if (OnMain) Plugin.Log.LogError(m); else _queue.Enqueue((2, m)); }
        public static void Debug(string m) { if (Plugin.Cfg != null && Plugin.Cfg.DebugLogging.Value) Info(m); }

        public static void Flush()
        {
            while (_queue.TryDequeue(out var e))
            {
                if (e.lvl == 0) Plugin.Log.LogInfo("[RT] " + e.msg);
                else if (e.lvl == 1) Plugin.Log.LogWarning("[RT] " + e.msg);
                else Plugin.Log.LogError("[RT] " + e.msg);
            }
        }
    }
}
