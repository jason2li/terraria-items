using System.Diagnostics;

namespace TerrariaItems.Sync;

/// <summary>
/// A progress counter for the console. In a terminal it redraws one line ("\r"); when output is redirected
/// (docker logs, files) it prints a line every 15 seconds instead, so logs don't fill with one huge line.
/// </summary>
public sealed class ConsoleProgress
{
    private static readonly bool Interactive = !Console.IsOutputRedirected;
    private readonly Stopwatch _sinceLine = Stopwatch.StartNew();
    private readonly Lock _lock = new();
    private string? _last;
    private bool _printedLast;

    public void Report(string text)
    {
        lock (_lock)
        {
            _last = text;
            _printedLast = false;
            if (Interactive)
            {
                Console.Write("\r" + text);
                _printedLast = true;
            }
            else if (_sinceLine.Elapsed >= TimeSpan.FromSeconds(15))
            {
                Console.WriteLine(text);
                _sinceLine.Restart();
                _printedLast = true;
            }
        }
    }

    /// <summary>Ends the progress line (terminal) or prints the final count (logs).</summary>
    public void Done()
    {
        lock (_lock)
        {
            if (_last == null) return;
            if (Interactive) Console.WriteLine();
            else if (!_printedLast) Console.WriteLine(_last);
            _last = null;
        }
    }
}
