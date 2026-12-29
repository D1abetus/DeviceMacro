using DeviceMacro.App;
using Xunit;

namespace DeviceMacro.Tests;

public class LogTests
{
    [Fact]
    public void The_log_tells_a_repeated_line_once_and_keeps_the_last_full_one()
    {
        string old = Paths.LogFile + ".old", mark = Guid.NewGuid().ToString();
        Log.Once(mark);
        Log.Once(mark);
        Assert.Equal(1, File.ReadAllLines(Paths.LogFile).Count(l => l.EndsWith(mark)));

        File.AppendAllText(Paths.LogFile, new string('x', Log.Full) + "\n");
        Log.Write("after");
        Assert.Contains(mark, File.ReadAllText(old));
        Assert.DoesNotContain(mark, File.ReadAllText(Paths.LogFile));
        File.Delete(old);
    }
}
