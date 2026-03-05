using System;
using System.Diagnostics;
using System.Threading.Tasks;

using Debug = UnityEngine.Debug;

namespace GameCI.EditorTools.Utilities
{
    public class EditorSystem {

        // execute program
        public static void RunProgram(string program, string args, ProcessWindowStyle windowStyle = ProcessWindowStyle.Hidden)
        {
            ProcessStartInfo ProcessInfo;
            System.Diagnostics.Process Process;

            ProcessInfo = new ProcessStartInfo(program);
            ProcessInfo.ArgumentList.Add(args);
            ProcessInfo.CreateNoWindow = windowStyle == ProcessWindowStyle.Hidden;
            ProcessInfo.UseShellExecute = false;
            ProcessInfo.WindowStyle = windowStyle;
            // redirect output
            ProcessInfo.RedirectStandardError = true;
            ProcessInfo.RedirectStandardOutput = true;

            Process = System.Diagnostics.Process.Start(ProcessInfo);

            // wait for process to exit
            Process.WaitForExit();

            // get logs
            string output = Process.StandardOutput.ReadToEnd();
            string error = Process.StandardError.ReadToEnd();

            // log output
            Debug.Log(output);

            // log error
            if(error.Length>0)
            Debug.LogError(error);
        }

        public static Process ExecuteCommand(string Command, bool visible = false, bool watchToEnd = true, bool shell = false)
        {
            ProcessStartInfo ProcessInfo;
            System.Diagnostics.Process Process;

            ProcessInfo = new ProcessStartInfo("cmd.exe", "/c " + Command);
            ProcessInfo.CreateNoWindow = true;
            ProcessInfo.UseShellExecute = shell;
            if (visible)
                ProcessInfo.WindowStyle = ProcessWindowStyle.Normal;
            else
                ProcessInfo.WindowStyle = ProcessWindowStyle.Hidden;
            // redirect output
            ProcessInfo.RedirectStandardError = !shell;
            ProcessInfo.RedirectStandardOutput = !shell;

            Process = System.Diagnostics.Process.Start(ProcessInfo);

            // wait for process to exit
            if (!watchToEnd) {
                return Process;
            }

            Process.WaitForExit();

            if(shell)
                return Process;

            // get logs
            string output = Process.StandardOutput.ReadToEnd();
            string error = Process.StandardError.ReadToEnd();

            // log output
            Debug.Log(output);

            // log error
            if(error.Length>0)
            Debug.LogError(error);
            return Process;
        }

        public static void ExecuteMultiLineCommand(string Command)
        {
            var lines=Command.Split("\\n");
            for (int i = 0; i < lines.Length; i++)
            {
                ExecuteCommand(lines[i]);
            }
        }

        public static async Task<Tuple<int,string>> RunShProcessAsync(string args)
        {
            string fileName = "C:\\Program Files\\Git\\bin\\sh.exe";
            args = $"-c \"{args}\"";
            using (var process = new Process
                   {
                       StartInfo =
                       {
                           FileName = fileName, Arguments = args,
                           UseShellExecute = false, CreateNoWindow = true,
                           RedirectStandardOutput = true, RedirectStandardError = true
                       },
                       EnableRaisingEvents = true
                   })
            {
                return await RunProcessAsync(process);
            }
        }

        public static async Task<Tuple<int,string>> RunProcessAsync(string args, string path = "")
        {
            string fileName = "cmd.exe";
            args = "/c " + args;
            using (var process = new Process
                   {
                       StartInfo =
                       {
                           FileName = fileName, Arguments = args,
                           UseShellExecute = false, CreateNoWindow = true,
                           RedirectStandardOutput = true, RedirectStandardError = true
                       },
                       EnableRaisingEvents = true
                   })
            {
                if (!String.IsNullOrEmpty(path)) {
                    process.StartInfo.WorkingDirectory = path;
                }
                return await RunProcessAsync(process);
            }
        }
        private static Task<Tuple<int,string>> RunProcessAsync(Process process)
        {
            var tcs = new TaskCompletionSource<Tuple<int,string>>();
            string output = "";
            string errorOutput = "";

            process.Exited += (s, ea) =>
            {
                var finalOutput = string.IsNullOrEmpty(errorOutput)
                    ? output
                    : output + System.Environment.NewLine + errorOutput;
                tcs.SetResult(
                    new Tuple<int, string>(
                        process.ExitCode,
                        finalOutput
                    )
                );
                // Debug.Log(process.ExitCode);
                // Debug.Log(finalOutput);
            };
            process.OutputDataReceived += (s, ea) =>
            {
                var outputChunk = string.IsNullOrEmpty(ea.Data) ? "" : ea.Data + System.Environment.NewLine;
                output += outputChunk;
                // Debug.Log(outputChunk);
            };
            process.ErrorDataReceived += (s, ea) =>
            {
                var errorOutputChunk = string.IsNullOrEmpty(ea.Data) ? "" : "ERROR:" + ea.Data + System.Environment.NewLine;
                errorOutput += errorOutputChunk;
                // Debug.Log(errorOutputChunk);
            };

            bool started = process.Start();
            if (!started)
            {
                //you may allow for the process to be re-used (started = false)
                //but I'm not sure about the guarantees of the Exited event in such a case
                throw new InvalidOperationException("Could not start process: " + process);
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            return tcs.Task;
        }
    }
}
