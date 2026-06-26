namespace AsapErpClone.Wpf.Services;

internal static class PersistenceDivergenceMonitor
{
    private static readonly object Sync = new();

    public static void Report(string scope, string message)
    {
        try
        {
            var root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                DataPersistenceRuntime.Options.AppName,
                "Logs");
            Directory.CreateDirectory(root);
            var path = Path.Combine(root, "persistence-divergence.log");
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{scope}] {message}";
            lock (Sync)
            {
                File.AppendAllLines(path, [line]);
            }
        }
        catch
        {
            // ignore monitoring failures
        }
    }
}
