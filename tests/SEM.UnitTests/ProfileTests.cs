using SEM.Core;
using Xunit;

namespace SEM.UnitTests;

/// <summary>Testni profil (D33).</summary>
public class ProfileTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData("test", "Test")]
    [InlineData("TEST", "Test")]
    public void Profile_name_is_normalized(string? value, string? expected) => Assert.Equal(expected, AppInfo.ReadProfile(value));

    [Theory]
    [InlineData("Test 1")]
    [InlineData("..\\x")]
    public void Profile_with_other_characters_is_rejected(string value) =>
        Assert.Throws<InvalidOperationException>(() => AppInfo.ReadProfile(value));

    [Fact]
    public void Test_profile_requires_local_database_and_marked_storage_root()
    {
        var root = Path.Combine(Path.GetTempPath(), "sem-profile-" + Guid.NewGuid().ToString("N"));
        var local = new SemLocations(Path.Combine(root, "Local"));
        var storage = Directory.CreateDirectory(Path.Combine(root, "Storage")).FullName;
        try
        {
            var db = Path.Combine(local.LocalRoot, "Database", "sem.db");
            Assert.Null(AppInfo.ValidateProfile(null, local, @"C:\drugje\sem.db", storage));
            Assert.Contains("ni v mapi profila", AppInfo.ValidateProfile("Test", local, @"C:\drugje\sem.db", null));
            Assert.Contains(AppInfo.TestRootMarker, AppInfo.ValidateProfile("Test", local, db, storage));
            File.WriteAllText(Path.Combine(storage, AppInfo.TestRootMarker), "test");
            Assert.Null(AppInfo.ValidateProfile("Test", local, db, storage));
            Assert.Null(AppInfo.ValidateProfile("Test", local, db, null));
        }
        finally { Directory.Delete(root, true); }
    }
}
