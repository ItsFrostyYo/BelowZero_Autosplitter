using System;
using System.Threading;
using System.Threading.Tasks;
using Voxif.IO;

namespace Voxif.Helpers {
    public class HelperTask : IDisposable {

        protected Task task;
        protected CancellationTokenSource tokenSource;
        public CancellationToken token;

        public bool IsCompleted => task?.IsCompleted ?? true;

        protected readonly Logger logger;

        public HelperTask(Logger logger = null) {
            this.logger = logger;
        }

        protected static void Sleep(int millisecondsTimeout = 50) => Thread.Sleep(millisecondsTimeout);

        protected Task Run(Action action) {
            if(!IsCompleted) {
                tokenSource.Cancel();
                task.Wait();
            }
            tokenSource = new CancellationTokenSource();
            token = tokenSource.Token;
            return task = Task.Run(() => {
                try {
                    action();
                    Log("Task terminated");
                } catch(OperationCanceledException) when(token.IsCancellationRequested) {
                    Log("Task canceled");
                } catch(Exception e) {
                    Log("Task aborted" + Environment.NewLine + e.ToString());
                }
            }, token);
        }

        protected virtual void Log(string msg) => logger?.Log("[Task] " + msg);

        public void Dispose() {
            Log("Dispose");
            if(tokenSource == null)
                return;
            tokenSource.Cancel();
            try {
                // Do not let an old hook publish pointers into the next process.
                task?.GetAwaiter().GetResult();
            } catch(OperationCanceledException) { }
            tokenSource.Dispose();
            tokenSource = null;
        }
    }
}
