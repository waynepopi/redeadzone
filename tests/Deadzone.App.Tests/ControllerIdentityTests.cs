using Deadzone.App.Input;
using Xunit;
using Origin = Deadzone.App.Input.WindowsControllerOrigin.Origin;

namespace Deadzone.App.Tests;

public sealed class ControllerIdentityTests
{
    private const string Model = "pad:SeriesX";

    [Fact]
    public void SerialKey_PreservesTheProfileAcrossFormattingChanges()
    {
        // A change to this persisted key would orphan existing profiles.
        const string expected = Model + "#serial:02D0A31BF752BED97386172EAF7A2520373BAA84D5554B4FC9050D993B801F08";
        Assert.Equal(expected, ControllerIdentity.SerialKey(Model, "60:40:90:DA:FE:BE"));
        Assert.Equal(expected, ControllerIdentity.SerialKey(Model, " 604090dafebe "));
        Assert.NotEqual(expected, ControllerIdentity.SerialKey(Model, "60:40:90:DA:FE:BF"));
        Assert.NotEqual(expected, ControllerIdentity.SerialKey("pad:Other", "604090DAFEBE"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("AB-123")]
    [InlineData("NO SERIAL")]
    [InlineData("unknown")]
    [InlineData("00:00:00:00:00:00")]
    [InlineData("FF-FF-FF-FF-FF-FF")]
    [InlineData("00:11:22:33:44:55")]
    [InlineData("000000000001")]
    [InlineData("0123456789")]
    [InlineData("123456")]
    public void SerialKey_RejectsMissingAndPlaceholderValues(string? serial)
    {
        Assert.Null(ControllerIdentity.SerialKey(Model, serial));
    }

    [Fact]
    public void DuplicateSerial_RemainsUntrustedAfterOnePadDisconnects()
    {
        var identities = new ControllerIdentity();
        var first = ControllerIdentity.SerialKey(Model, "60:40:90:DA:FE:BE");
        var duplicate = ControllerIdentity.SerialKey(Model, "604090dafebe");
        var other = ControllerIdentity.SerialKey(Model, "60:40:90:DA:FE:BF");

        identities.RejectDuplicates([first, other, null]);
        identities.RejectDuplicates([other, first, null]);
        Assert.True(identities.IsReliable(first));
        Assert.True(identities.IsReliable(other));
        Assert.False(identities.IsReliable(null));

        identities.RejectDuplicates([first, other, duplicate]);
        Assert.False(identities.IsReliable(first));
        Assert.False(identities.IsReliable(duplicate));
        Assert.True(identities.IsReliable(other));

        identities.RejectDuplicates([duplicate, other]);
        Assert.False(identities.IsReliable(duplicate));
        Assert.True(identities.IsReliable(other));
    }

    [Theory]
    [InlineData(@"SWD\HIDMAESTRO_VID_045E_PID_0B13&IG_00\HM_0000")]
    [InlineData(@"\\?\swd#hidmaestro#HM_0001#{GUID}")]
    [InlineData(@"\\?\HID#HidMaestro_VID_045E_PID_0B13&IG_00#example#{GUID}")]
    public void VirtualOutput_MatchesHidMaestroRegardlessOfCaseOrSlot(string path)
    {
        Assert.Equal(Origin.Virtual, WindowsControllerOrigin.Identify(path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("XInput#1")]
    [InlineData(@"HID\VID_045E&PID_0B13&IG_00\Example")]
    public void SlotOrSharedXboxProductId_AloneCannotProveDeviceOrigin(string? path)
    {
        Assert.Equal(Origin.Unknown, WindowsControllerOrigin.Identify(path));
    }
}
