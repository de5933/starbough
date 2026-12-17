using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.World;

namespace Starbough.Simulation.Tests.World;

public class FrameMembershipTests
{
    private static readonly ReferenceFrame Root = new("system", null);
    private static readonly ReferenceFrame Station = new("station", Root);
    private static readonly ReferenceFrame Ring = new("ring", Station, UniformMotion.Spinning(Vector3d.Zero, new Vector3d(0, 0, 0.3)));
    private static readonly ReferenceFrame Ship = new("ship", Station, UniformMotion.Fixed(new Vector3d(0, 0, 10)));
    private static readonly ReferenceFrame Shuttle = new("shuttle", Ring, UniformMotion.Fixed(new Vector3d(0, 50, 0)));

    private static ModelLayout Box(Vector3d centre, Vector3d half) =>
        ModelLayout.Empty with { Bounds = [new OrientedBox("b", centre, Quaterniond.Identity, half)] };

    private static readonly List<FrameRegion> Regions =
    [
        new(Station, ModelLayout.Empty, FrameKinematics.Of(Station, 0)),
        new(Ring, Box(Vector3d.Zero, new Vector3d(100, 100, 6.5)), FrameKinematics.Of(Ring, 0)),
        new(Ship, Box(new Vector3d(0, 0, 0), new Vector3d(4, 4, 4)), FrameKinematics.Of(Ship, 0)), // z 6..14 in the station
        new(Shuttle, Box(Vector3d.Zero, new Vector3d(3, 3, 3)), FrameKinematics.Of(Shuttle, 0)),
    ];

    private static FrameRegion In(ReferenceFrame f) => Regions.Single(r => ReferenceEquals(r.Frame, f));

    [Fact]
    public void Stays_in_its_frame_while_inside_it_even_where_another_overlaps()
    {
        Assert.Same(Ring, FrameMembership.Choose(In(Ring), new Vector3d(0, 0, 6.2), Regions));
        Assert.Same(Ship, FrameMembership.Choose(In(Ship), new Vector3d(0, 0, 6.2), Regions));
    }

    [Fact]
    public void Leaving_into_another_frame_joins_it()
    {
        Assert.Same(Ship, FrameMembership.Choose(In(Ring), new Vector3d(0, 0, 7), Regions));
        Assert.Same(Ring, FrameMembership.Choose(In(Ship), new Vector3d(0, 0, 5.9), Regions));
    }

    [Fact]
    public void Leaving_into_nothing_falls_back_to_open_space()
    {
        Assert.Same(Station, FrameMembership.Choose(In(Ship), new Vector3d(0, 0, 30), Regions));
        Assert.Same(Station, FrameMembership.Choose(In(Station), new Vector3d(0, 0, 30), Regions));
    }

    [Fact]
    public void Open_space_hands_over_to_whatever_bounded_frame_it_drifts_into()
    {
        Assert.Same(Ship, FrameMembership.Choose(In(Station), new Vector3d(1, 1, 12), Regions));
    }

    [Fact]
    public void A_frame_nested_inside_the_current_one_takes_over_where_it_claims_space()
    {
        Assert.Same(Shuttle, FrameMembership.Choose(In(Ring), new Vector3d(0, 51, 0), Regions));
        Assert.Same(Ring, FrameMembership.Choose(In(Shuttle), new Vector3d(0, 54, 0), Regions)); // stepped out of the shuttle
    }
}
