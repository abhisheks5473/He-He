using System.IO;
using Saraj.Platform.Shell;

namespace Saraj.Platform.Tests;

public class StartMenuTests
{
    [Fact]
    public void A_shortcut_is_made_read_back_and_removed_in_its_folder()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"saraj-startmenu-{Guid.NewGuid():N}");
        var target = Path.Combine(Environment.SystemDirectory, "notepad.exe"); // a path with no 8.3 short form
        try
        {
            Assert.False(StartMenu.Exists(folder));
            Assert.Null(StartMenu.Target(folder));

            StartMenu.Create(target, folder);
            Assert.True(StartMenu.Exists(folder));
            Assert.Equal(target, StartMenu.Target(folder), ignoreCase: true);

            StartMenu.Create(target, folder); // making it again replaces it
            StartMenu.Remove(folder);
            Assert.False(StartMenu.Exists(folder));
            StartMenu.Remove(folder); // removing a missing one is fine
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
