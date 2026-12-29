using Serilog;
using Serilog.Core;
using Serilog.Formatting.Compact;

namespace CellSight.Core;

public static class Logs
{
    /// <summary>One JSON object per line, the form that Splunk and similar tools index directly.</summary>
    public static Logger ToFolder(string folder) => new LoggerConfiguration()
        .WriteTo.File(new CompactJsonFormatter(), Path.Combine(folder, "cellsight-.jsonl"),
            rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14)
        .CreateLogger();
}
