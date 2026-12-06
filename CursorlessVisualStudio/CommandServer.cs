using System;
using System.IO;
using System.Text;
using CursorlessVisualStudio.Core;

namespace CursorlessVisualStudio
{
    /// <summary>
    /// Visual Studio side of the file-based RPC used by Talon's community command client.
    /// Talon writes request.json, presses the trigger key in the foreground IDE, and waits for
    /// response.json. Only the IDE that receives the key press answers, which routes the request.
    /// </summary>
    internal static class CommandServer
    {
        // Must match user.command_server_directory() for Visual Studio on the Talon side.
        private const string DirectoryName = "visual-studio-command-server";
        private const long MaxRequestBytes = 1024 * 1024;
        private static readonly TimeSpan RequestLifetime = TimeSpan.FromSeconds(3);

        private static string DirectoryPath => Path.Combine(Path.GetTempPath(), DirectoryName);
        private static string PrePhraseSignalPath => Path.Combine(DirectoryPath, "signals", "prePhrase");
        private static string DiagnosticPath => Path.Combine(DirectoryPath, "visual-studio.log");

        internal static void Log(string message)
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                File.AppendAllText(DiagnosticPath,
                    $"{DateTime.UtcNow:O} {message}{Environment.NewLine}",
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch
            {
                // Diagnostics must never interfere with command execution.
            }
        }

        /// <summary>Talon only talks to the IDE once this directory exists.</summary>
        public static void EnsureDirectory()
        {
            try
            {
                Directory.CreateDirectory(Path.Combine(DirectoryPath, "signals"));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>
        /// Changes each time Talon starts recognising a phrase (it touches the signal file).
        /// </summary>
        public static DateTime PrePhraseSignal()
        {
            try
            {
                return File.GetLastWriteTimeUtc(PrePhraseSignalPath);
            }
            catch (IOException) { return default; }
            catch (UnauthorizedAccessException) { return default; }
        }

        /// <summary>
        /// Runs the waiting Talon request and acknowledges it. Returns null on success, otherwise
        /// the error that was reported to Talon.
        /// </summary>
        public static string? Execute(Action<SpokenCommand> run)
        {
            var requestPath = Path.Combine(DirectoryPath, "request.json");
            string? uuid = null;
            string? error = null;
            Log("Command trigger received.");
            try
            {
                var info = new FileInfo(requestPath);
                if (!info.Exists) { Log("Trigger received, but request.json was missing."); return "No Talon request is waiting."; }
                if (info.Length > MaxRequestBytes) throw new InvalidOperationException("The Talon request is too large.");
                if (DateTime.UtcNow - info.LastWriteTimeUtc > RequestLifetime)
                    throw new InvalidOperationException("The Talon request is out of date and was ignored.");
                string json;
                using (var stream = new FileStream(requestPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    json = reader.ReadToEnd();
                var request = CommandServerRequest.Parse(json);
                uuid = request.Uuid;
                Log($"Request parsed (uuid: {uuid}). Executing command.");
                run(CursorlessCommandReader.Read(request));
                Log($"Command execution completed (uuid: {uuid}).");
            }
            catch (Exception exception)
            {
                // A missed exception here leaves Talon waiting until its RPC timeout. Always
                // record unexpected failures and continue to the response-writing path.
                error = exception.Message;
                Log($"Command failed (uuid: {uuid ?? "unparsed"}): {exception}");
            }
            // Without a uuid there is nothing Talon would accept as a reply; it reports its own timeout.
            if (uuid != null)
            {
                try
                {
                    WriteResponse(CommandServerResponse.Create(uuid, error));
                    Log($"Response written (uuid: {uuid}, error: {error ?? "none"}).");
                }
                catch (Exception exception)
                {
                    error = "Could not reply to Talon: " + exception.Message;
                    Log($"Response write failed (uuid: {uuid}): {exception}");
                }
            }
            return error;
        }

        private static void WriteResponse(string content)
        {
            var responsePath = Path.Combine(DirectoryPath, "response.json");
            var temporaryPath = responsePath + "." + Guid.NewGuid().ToString("N");
            // Talon polls response.json, so publish it complete with a rename.
            File.WriteAllText(temporaryPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            try
            {
                File.Delete(responsePath);
                File.Move(temporaryPath, responsePath);
            }
            catch
            {
                File.Delete(temporaryPath);
                throw;
            }
        }
    }
}
