// FarmOS — hosts a player script on a background thread and marshals
// game-world calls (move, sleep, …) back to the main thread.
using System;
using System.Collections.Concurrent;
using System.Threading;

namespace FarmOS.Scripting
{
    /// <summary>A call the script wants the game (main thread) to perform.</summary>
    public class HostCall
    {
        public string Name;
        public object[] Args;
        public int Line;

        private readonly ManualResetEventSlim done = new ManualResetEventSlim(false);
        private object result;
        private string error;

        public bool IsDone => done.IsSet;
        public void Finish(object value) { result = value; done.Set(); }
        public void Fail(string message) { error = message; done.Set(); }

        /// <summary>Blocks the script thread until the game finishes the call.</summary>
        public object Await(CancellationToken cancel)
        {
            done.Wait(cancel);
            if (error != null) throw new PyError(error, Line);
            return result;
        }
    }

    public enum ScriptState { Idle, Running, Finished, Failed, Stopped }

    /// <summary>
    /// Owns one running script. The device (e.g. DroneController) pumps
    /// <see cref="TryDequeueCall"/> and <see cref="TryDequeueOutput"/> from Update().
    /// </summary>
    public class ScriptRuntime
    {
        public ScriptState State { get; private set; } = ScriptState.Idle;
        /// <summary>Set when State is Failed: user-facing error text.</summary>
        public string ErrorText { get; private set; }
        public int ErrorLine { get; private set; } = -1;

        private readonly ConcurrentQueue<HostCall> calls = new ConcurrentQueue<HostCall>();
        private readonly ConcurrentQueue<string> output = new ConcurrentQueue<string>();
        private CancellationTokenSource cts;
        private Thread thread;
        private volatile HostCall current;        // the call the script is waiting in

        public PyInterpreter Interpreter { get; private set; }

        /// <summary>
        /// Registers a game-side function. It appears in Python under
        /// <paramref name="pyName"/> and, when called, blocks the script until the
        /// main thread finishes it via HostCall.Finish/Fail.
        /// </summary>
        public void BindDeviceCall(string pyName, string lockId)
        {
            Interpreter.RegisterHost(pyName, lockId, (args, line) =>
            {
                var call = new HostCall { Name = pyName, Args = args, Line = line };
                current = call;
                calls.Enqueue(call);
                // While it waits, the script stands still: let Snapshot() look at it.
                Monitor.Exit(Interpreter.RunLock);
                try { return call.Await(cts.Token); }
                finally { Monitor.Enter(Interpreter.RunLock); current = null; }
            });
        }

        public ScriptRuntime(Func<string, bool> isUnlocked)
        {
            Interpreter = new PyInterpreter { IsUnlocked = isUnlocked ?? (_ => true) };
            Interpreter.Output = line => output.Enqueue(line);
        }

        /// <param name="state">From Snapshot(): carry on from there.</param>
        public void Start(string source, byte[] state = null)
        {
            if (State == ScriptState.Running) return;
            cts = new CancellationTokenSource();
            Interpreter.Cancel = cts.Token;
            State = ScriptState.Running;
            ErrorText = null;
            ErrorLine = -1;

            thread = new Thread(() =>
            {
                Monitor.Enter(Interpreter.RunLock);
                try
                {
                    Interpreter.Run(source, state);
                    State = ScriptState.Finished;
                }
                catch (OperationCanceledException)
                {
                    State = ScriptState.Stopped;
                }
                catch (PyError pe)
                {
                    ErrorText = pe.Message;
                    ErrorLine = pe.Line;
                    State = ScriptState.Failed;
                }
                catch (Exception ex)
                {
                    ErrorText = "Internal error: " + ex.Message;
                    State = ScriptState.Failed;
                }
                finally { Monitor.Exit(Interpreter.RunLock); }
            }, 4 * 1024 * 1024)
            { IsBackground = true, Name = "FarmOS Script" };
            thread.Start();
        }

        public void Stop()
        {
            if (State != ScriptState.Running) return;
            cts?.Cancel();
            // fail any call still waiting so nothing dangles
            while (calls.TryDequeue(out HostCall c)) c.Fail("stopped");
        }

        /// <summary>
        /// Everything needed to carry this script on later: where it is in every
        /// function, all its variables, and the call it is waiting in (which will be
        /// made again). Main thread. Null if it isn't running or wouldn't hold still.
        /// </summary>
        public byte[] Snapshot(int timeoutMs = 250)
        {
            if (State != ScriptState.Running) return null;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Interpreter.PauseRequested = true;
            try
            {
                while (watch.ElapsedMilliseconds < timeoutMs && State == ScriptState.Running)
                {
                    if (!Monitor.TryEnter(Interpreter.RunLock, 5)) continue;
                    try
                    {
                        // A call that is done but not picked up yet: give the script a moment to take it.
                        HostCall c = current;
                        if ((c == null || !c.IsDone) && Interpreter.HasPlace) return Interpreter.WriteState();
                    }
                    finally { Monitor.Exit(Interpreter.RunLock); }
                    Thread.Sleep(1);
                }
                return null;
            }
            finally { Interpreter.PauseRequested = false; }
        }

        public bool IsAlive => thread != null && thread.IsAlive;

        public bool TryDequeueCall(out HostCall call) => calls.TryDequeue(out call);
        public bool TryDequeueOutput(out string line) => output.TryDequeue(out line);
    }
}
