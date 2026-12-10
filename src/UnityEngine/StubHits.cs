using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;

namespace UnityEngine;

// Kept on the exact declaration so the binding checker can distinguish overloads.
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor | AttributeTargets.Field)]
internal sealed class ApiStubAttribute : Attribute { }

internal static class StubHits
{
    private static Session active;
    private static int nextId;

    // Like the player itself, the collector supports one run at a time.
    internal static Session Begin()
    {
        var session = new Session(Interlocked.Increment(ref nextId));
        if (Interlocked.CompareExchange(ref active, session, null) != null)
            throw new InvalidOperationException("A stub hit collection is already active.");
        return session;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Record(string member, ref int seen)
    {
        Session session = Volatile.Read(ref active);
        if (session != null && Volatile.Read(ref seen) != session.Id)
            session.Add(member, ref seen);
    }

    internal sealed class Session(int id) : IDisposable
    {
        private readonly SortedDictionary<string, List<string>> hits = new(StringComparer.Ordinal);
        internal int Id { get; } = id;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Add(string member, ref int seen)
        {
            lock (hits)
            {
                if (seen == Id || Volatile.Read(ref active) != this)
                    return;
                if (!hits.TryGetValue(member, out var sites))
                    hits.Add(member, sites = new List<string>());
                var trace = new StackTrace();
                string caller = "<unknown>";
                foreach (var frame in trace.GetFrames())
                {
                    var method = frame.GetMethod();
                    if (method?.DeclaringType is not { } type || type.Assembly == typeof(StubHits).Assembly)
                        continue;
                    caller = $"{type.FullName}.{method.Name}";
                    break;
                }
                sites.Add(caller);
                Volatile.Write(ref seen, Id);
            }
        }

        internal IReadOnlyDictionary<string, int> Counts()
        {
            var result = new SortedDictionary<string, int>(StringComparer.Ordinal);
            lock (hits)
                foreach (var (key, sites) in hits)
                    result.Add(key, sites.Count);
            return result;
        }

        public void Dispose() => Interlocked.CompareExchange(ref active, null, this);
    }
}
