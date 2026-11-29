using GitGui.App.Views;

namespace GitGui.UnitTests.Presentation;

/// <summary>Turning the folder picker's answer into a path for the Clone and New repository dialogs.</summary>
public sealed class PickedFolderTests
{
    [Fact]
    public void A_drive_root_returned_as_a_relative_uri_is_read_as_its_text_instead_of_throwing() =>
        Assert.Equal("J:", PickedFolder.LocalPath(new Uri("J:", UriKind.Relative)));

    [Fact]
    public void An_ordinary_folder_gives_its_local_path() =>
        Assert.Equal(Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ledger")), PickedFolder.LocalPath(new Uri(Path.Combine(Path.GetTempPath(), "ledger"))));

    [Theory]
    [InlineData("content://media/folder")]
    [InlineData("https://example.com/share")]
    public void A_location_off_this_computer_gives_no_path(string uri) =>
        Assert.Null(PickedFolder.LocalPath(new Uri(uri)));

    [Fact]
    public void Nothing_picked_gives_no_path() => Assert.Null(PickedFolder.LocalPath(null));
}
