using System.Numerics;
using SimpleFps.Core.Bsp;

namespace SimpleFps.Core.Weapons;

/// <summary>One line an instant hit traced, for the game's tracers and hit marks.</summary>
/// <param name="Shooter">Who fired it.</param>
/// <param name="Gun">Its gun's place in the arsenal.</param>
/// <param name="From">Where it started: the shooter's eye.</param>
/// <param name="To">Where it stopped, or its full reach if it hit nothing.</param>
/// <param name="Target">The player it stopped in, or -1.</param>
/// <param name="HitWall">It stopped at the world or a moving thing, such as a door.</param>
/// <param name="Normal">Which way the surface it stopped at faces.</param>
/// <param name="Surface">The flags of the wall it stopped at, such as sky.</param>
/// <param name="Model">The brush model it stopped at: 0 for the world, otherwise a door, lift or other moving thing.</param>
public readonly record struct ShotLine(
    int Shooter,
    int Gun,
    Vector3 From,
    Vector3 To,
    int Target,
    bool HitWall,
    Vector3 Normal,
    SurfaceFlags Surface,
    int Model);

/// <summary>The geometry of instant hits.</summary>
public static class InstantHit
{
    /// <summary>
    /// Where a line from <paramref name="from"/> along <paramref name="direction"/> first meets a box,
    /// if it does within <paramref name="reach"/>. A line starting inside the box meets it at once.
    /// </summary>
    /// <param name="normal">The face it went in by, or backwards along the line if it started inside.</param>
    public static bool LineMeetsBox(Vector3 from, Vector3 direction, float reach, Vector3 min, Vector3 max, out float distance, out Vector3 normal)
    {
        const float Flat = 1e-8f;

        float enter = 0f;
        float leave = reach;
        int enterAxis = -1;
        float enterSign = 0f;
        distance = 0f;
        normal = default;
        for (int axis = 0; axis < 3; axis++)
        {
            float start = from[axis];
            float step = direction[axis];
            if (MathF.Abs(step) < Flat)
            {
                if (start < min[axis] || start > max[axis])
                {
                    return false;
                }

                continue;
            }

            // Going up an axis, the line enters by the low face, which faces down it.
            float near = (min[axis] - start) / step;
            float far = (max[axis] - start) / step;
            float sign = -1f;
            if (near > far)
            {
                (near, far) = (far, near);
                sign = 1f;
            }

            if (near > enter)
            {
                enter = near;
                enterAxis = axis;
                enterSign = sign;
            }

            leave = MathF.Min(leave, far);
            if (enter > leave)
            {
                return false;
            }
        }

        distance = enter;
        normal = enterAxis switch
        {
            0 => new Vector3(enterSign, 0, 0),
            1 => new Vector3(0, enterSign, 0),
            2 => new Vector3(0, 0, enterSign),
            _ => -direction,
        };
        return true;
    }

    /// <summary>
    /// Turns an aim into a pellet's line: somewhere in an oval around it, <paramref name="wide"/>
    /// degrees at most to the side and <paramref name="high"/> up or down. <paramref name="turn"/>
    /// and <paramref name="out"/> are dice from 0 to 1. Taking the distance out straight from a die,
    /// rather than spreading pellets evenly over the oval, bunches them towards the middle.
    /// </summary>
    public static Vector3 Stray(Vector3 forward, Vector3 right, Vector3 up, float wide, float high, float turn, float @out)
    {
        float angle = turn * MathF.Tau;
        float side = MathF.Tan(float.DegreesToRadians(wide)) * MathF.Cos(angle) * @out;
        float rise = MathF.Tan(float.DegreesToRadians(high)) * MathF.Sin(angle) * @out;
        return Vector3.Normalize(forward + (right * side) + (up * rise));
    }
}
