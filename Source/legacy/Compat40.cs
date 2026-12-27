// FFmpeg Forge legacy edition (.NET Framework 4.0: Windows XP SP3, Vista, 7, 8, 10): the few .NET 4.5 methods used by
// the application, written with .NET 4.0. Compiled only in the legacy build (build-legacy.sh, FORGE_LEGACY).
using System.IO;
using System.Threading.Tasks;

namespace FFmpegForge
{
    public static class Compat40
    {
        /// StreamReader.ReadToEndAsync (.NET 4.5): the stream is read on its own thread, so stdout and stderr of a
        /// process are drained at the same time as before (no deadlock on a full pipe).
        public static Task<string> ReadToEndAsync(this StreamReader r)
        {
            return Task.Factory.StartNew(() => r.ReadToEnd(), TaskCreationOptions.LongRunning);
        }
    }
}
