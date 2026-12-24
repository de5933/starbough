namespace Starbough.Hosting;

/// <summary>One client's player and the world it is in. Use only on the thread that ticks the <see cref="WorldHost"/>.</summary>
public sealed class PlayerSession(WorldHost host, string clientId)
{
    public string PlayerId { get; } = $"player-{clientId[..Math.Min(8, clientId.Length)]}";

    /// <summary>The world the player is in; null before joining one.</summary>
    public HostedWorld? World { get; private set; }

    /// <summary>Moves the player into <paramref name="target"/> at its spawn (out of the world it was in, if any). Returns the hello to send.</summary>
    public HelloMessage Join(HostedWorld target)
    {
        Leave();
        target.World.AddPlayer(PlayerId);
        World = target;
        return Hello(target);
    }

    /// <summary>Takes the player out of its world, if it is in one.</summary>
    public void Leave()
    {
        World?.World.Remove(PlayerId);
        World = null;
    }

    /// <summary>
    /// Acts on a message (untrusted) about the player or its world. Pings and joins are the host's to answer, and ignored here.
    /// </summary>
    public void Handle(ClientMessage message)
    {
        if (World is not { } hosted)
        {
            return;
        }

        var world = hosted.World;
        switch (message)
        {
            case InputMessage input:
                world.SetInput(PlayerId, MessageMapping.ToInput(input), MessageMapping.ViewFrame(input), input.Teleport);
                break;
            case TimeWarpMessage warp:
                // Only the sign counts, one rung per message, clamped to the ladder. Warp is per world.
                hosted.Warp.Change(Math.Sign(warp.Step));
                break;
            case TravelMessage travel when MessageMapping.Id(travel.Point) is { } point:
                world.Teleport(PlayerId, point);
                break;
            case SetCourseMessage course when MessageMapping.Id(course.Station) is { } station:
                world.SetCourse(PlayerId, station);
                break;
            case ResumeMessage resume when MessageMapping.ToResume(resume) is { } spot:
                world.Resume(PlayerId, spot.Frame, spot.Position, spot.Orientation, spot.Facing);
                break;
        }
    }

    private HelloMessage Hello(HostedWorld hosted)
    {
        var world = hosted.World;
        var frames = world.System.Frames.Frames
            .OrderBy(f => f.Depth)
            .Select(f =>
            {
                var entry = world.System.Entries.GetValueOrDefault(f.Id);
                return new FrameInfo(
                    f.Id,
                    f.Parent?.Id,
                    MessageMapping.Wire(f.SampleMotion(0).AngularVelocity),
                    entry?.Model,
                    entry?.Body is { } body ? MessageMapping.ToMessage(body) : null,
                    entry?.Autopilot?.Stations.Select(d => new StationInfo(d.Frame, d.Name)).ToList());
            })
            .ToList();
        var s = world.Settings;
        return new HelloMessage(
            clientId,
            host.Clock.TicksPerSecond,
            Protocol.Version,
            PlayerId,
            new SystemInfo(world.System.Name, frames, world.System.Sky is { } sky ? MessageMapping.ToMessage(sky) : null),
            new PlayerInfo(world.SpawnFrame.Id, s.Height, s.Radius, s.EyeOffset, MessageMapping.Wire(world.SpawnPoint.Forward)),
            hosted.Id,
            host.Worlds.Select(w => new WorldInfo(w.Id, w.Name)).ToList(),
            world.TravelPoints.Select(MessageMapping.ToMessage).ToList());
    }
}
