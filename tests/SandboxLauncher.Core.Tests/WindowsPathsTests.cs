using SandboxLauncher.Core.Sandbox;

namespace SandboxLauncher.Core.Tests;

[TestClass]
public sealed class WindowsPathsTests
{
    [TestMethod]
    [DataRow(@"C:\Users\me\setup.exe")]
    [DataRow(@"d:\x")]
    [DataRow(@"\\server\share\setup.exe")]
    public void FullPath_Checked_IsFullyQualified(string path)
    {
        Assert.IsTrue(WindowsPaths.IsFullyQualified(path));
    }

    [TestMethod]
    [DataRow(@"setup.exe")]
    [DataRow(@"folder\setup.exe")]
    [DataRow(@"\folder\setup.exe")]
    [DataRow(@"C:setup.exe")]
    [DataRow(@"C:")]
    [DataRow(@"..\setup.exe")]
    [DataRow("")]
    [DataRow("   ")]
    public void RelativeOrDriveOnlyPath_Checked_IsNotFullyQualified(string path)
    {
        Assert.IsFalse(WindowsPaths.IsFullyQualified(path));
    }

    [TestMethod]
    [DataRow(@"C:\a""b.exe")]
    [DataRow(@"C:\a<b.exe")]
    [DataRow(@"C:\a>b.exe")]
    [DataRow(@"C:\a|b.exe")]
    [DataRow(@"C:\a*.exe")]
    [DataRow(@"C:\a?.exe")]
    [DataRow("C:\\a\tb.exe")]
    [DataRow("C:\\a\0b.exe")]
    public void PathWithInvalidCharacter_Checked_IsNotFullyQualified(string path)
    {
        Assert.IsFalse(WindowsPaths.IsFullyQualified(path));
    }

    [TestMethod]
    [DataRow(@"\\?\C:\setup.exe")]
    [DataRow(@"\\.\PhysicalDrive0")]
    [DataRow(@"\\\server\share")]
    public void DevicePathPrefix_Checked_IsRefused(string path)
    {
        Assert.IsFalse(WindowsPaths.IsFullyQualified(path));
    }

    [TestMethod]
    [DataRow(@"C:\Users\me\setup.exe", "setup.exe")]
    [DataRow(@"C:\Users\me\", "me")]
    [DataRow("C:/Users/me/setup.exe", "setup.exe")]
    [DataRow("setup.exe", "setup.exe")]
    public void Path_FileNameTaken_IsLastPart(string path, string expected)
    {
        Assert.AreEqual(expected, WindowsPaths.FileName(path));
    }

    [TestMethod]
    [DataRow(@"C:\Users\me\setup.exe", @"C:\Users\me")]
    [DataRow(@"C:\x", @"C:\")]
    [DataRow(@"\\server\share\setup.exe", @"\\server\share")]
    [DataRow("setup.exe", "")]
    public void Path_FolderTaken_IsEverythingBeforeLastPart(string path, string expected)
    {
        Assert.AreEqual(expected, WindowsPaths.Folder(path));
    }

    [TestMethod]
    public void FolderWithTrailingSlash_Combined_HasOneSeparator()
    {
        Assert.AreEqual(@"C:\runs\abc", WindowsPaths.Combine(@"C:\runs\", @"\abc"));
    }

    [TestMethod]
    public void PathWithSpaces_Quoted_IsWrappedInQuotes()
    {
        Assert.AreEqual(@"""C:\Program Files\x.exe""", WindowsPaths.Quote(@"C:\Program Files\x.exe"));
    }

    [TestMethod]
    public void TextWithQuote_Quoted_Throws()
    {
        Assert.ThrowsExactly<ArgumentException>(() => WindowsPaths.Quote("a\"b"));
    }

    [TestMethod]
    [DataRow("setup.exe")]
    [DataRow("my file (1).msi")]
    public void PlainName_Checked_IsPlainFileName(string name)
    {
        Assert.IsTrue(WindowsPaths.IsPlainFileName(name));
    }

    [TestMethod]
    [DataRow(@"a\b.exe")]
    [DataRow("a/b.exe")]
    [DataRow("a:b.exe")]
    [DataRow("a?.exe")]
    [DataRow(".")]
    [DataRow("..")]
    [DataRow(" .. ")]
    [DataRow("")]
    [DataRow(" ")]
    [DataRow("a\nb")]
    public void NameWithSeparatorOrBadCharacter_Checked_IsNotPlainFileName(string name)
    {
        Assert.IsFalse(WindowsPaths.IsPlainFileName(name));
    }
}
