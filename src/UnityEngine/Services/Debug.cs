// UnityEngine shim: Debug (documented Unity API semantics).
// Runtime hook (internal): Debug.Sink (IDebugSink) receives every message and draw request.
//   Default sink writes to Console (Error/Assert/Exception -> stderr). DrawLine/DrawRay are no-ops by default.
// Every log call also fans out to Application.RegisterLogCallback handlers.
using System;

namespace UnityEngine
{
    internal interface IDebugSink
    {
        void Write(LogType type, string message, Object context);
        void DrawLine(Vector3 start, Vector3 end, Color color, float duration);
    }

    internal sealed class ConsoleDebugSink : IDebugSink
    {
        public void Write(LogType type, string message, Object context)
        {
            bool err = type == LogType.Error || type == LogType.Assert || type == LogType.Exception;
            string line = "[" + type + "] " + message;
            if (err) Console.Error.WriteLine(line);
            else Console.WriteLine(line);
        }

        public void DrawLine(Vector3 start, Vector3 end, Color color, float duration) { }
    }

    public static partial class Debug
    {
        internal static IDebugSink Sink = new ConsoleDebugSink();
        private static bool _isDebugBuild;

        public static bool isDebugBuild { get { return _isDebugBuild; } internal set { _isDebugBuild = value; } }

        public static void Log(object message)
        {
            Emit(LogType.Log, message, null);
        }

        public static void Log(object message, Object context)
        {
            Emit(LogType.Log, message, context);
        }

        public static void LogWarning(object message)
        {
            Emit(LogType.Warning, message, null);
        }

        public static void LogWarning(object message, Object context)
        {
            Emit(LogType.Warning, message, context);
        }

        public static void LogError(object message)
        {
            Emit(LogType.Error, message, null);
        }

        public static void LogError(object message, Object context)
        {
            Emit(LogType.Error, message, context);
        }

        public static void LogException(Exception exception)
        {
            LogExceptionInternal(exception, null);
        }

        public static void LogException(Exception exception, Object context)
        {
            LogExceptionInternal(exception, context);
        }

        /// <summary>Editor breakpoint in Unity. No-op in the web player shim.</summary>
        public static void Break() { }

        public static void DrawLine(Vector3 start, Vector3 end, Color color, float duration)
        {
            Sink.DrawLine(start, end, color, duration);
        }

        public static void DrawLine(Vector3 start, Vector3 end, Color color)
        {
            Sink.DrawLine(start, end, color, 0f);
        }

        public static void DrawLine(Vector3 start, Vector3 end)
        {
            Sink.DrawLine(start, end, Color.white, 0f);
        }

        public static void DrawRay(Vector3 start, Vector3 dir, Color color, float duration)
        {
            Sink.DrawLine(start, start + dir, color, duration);
        }

        public static void DrawRay(Vector3 start, Vector3 dir, Color color)
        {
            Sink.DrawLine(start, start + dir, color, 0f);
        }

        public static void DrawRay(Vector3 start, Vector3 dir)
        {
            Sink.DrawLine(start, start + dir, Color.white, 0f);
        }

        private static void Emit(LogType type, object message, Object context)
        {
            string text = message == null ? "null" : message.ToString();
            Sink.Write(type, text, context);
            Application.DispatchLog(text, string.Empty, type);
        }

        private static void LogExceptionInternal(Exception exception, Object context)
        {
            string text = exception == null ? "null exception" : exception.ToString();
            Sink.Write(LogType.Exception, text, context);
            Application.DispatchLog(text, exception == null ? string.Empty : exception.StackTrace ?? string.Empty, LogType.Exception);
        }
    }
}
