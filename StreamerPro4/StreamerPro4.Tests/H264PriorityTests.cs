using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public class H264PriorityTests
{
    [Fact]
    public void A_normal_frame_can_be_dropped_and_only_its_priority_changes()
    {
        byte[] p = { 0, 0, 0, 1, 0x09, 0x30, 0, 0, 0, 1, 0x61, 0x9A, 0x60, 0x7F, 0, 0, 1, 0x61, 0x11 };
        Assert.True(H264Priority.Relax(p));
        Assert.Equal(new byte[] { 0, 0, 0, 1, 0x09, 0x30, 0, 0, 0, 1, 0x41, 0x9A, 0x60, 0x7F, 0, 0, 1, 0x41, 0x11 }, p);
    }

    [Fact]
    public void A_keyframe_is_left_alone()
    {
        byte[] p = { 0, 0, 0, 1, 0x67, 0x64, 0, 0, 0, 1, 0x68, 0xEB, 0, 0, 0, 1, 0x65, 0x88 };
        var before = p.ToArray();
        Assert.False(H264Priority.Relax(p));
        Assert.Equal(before, p);
    }

    [Fact]
    public void Frames_that_could_already_be_dropped_stay_the_same()
    {
        byte[] p = { 0, 0, 1, 0x41, 0x9A, 0, 0, 1, 0x01, 0x9E };
        var before = p.ToArray();
        Assert.True(H264Priority.Relax(p));
        Assert.Equal(before, p);
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0, 0 })]
    [InlineData(new byte[] { 0, 0, 1 })]
    public void Short_packets_do_not_break_it(byte[] p) => H264Priority.Relax(p);
}
