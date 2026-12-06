using System.Numerics;

namespace SimpleFps.Core.Collision;

/// <summary>Where a straight line meets a box lined up with the axes.</summary>
public static class LineBox
{
    /// <summary>
    /// Where a line from <paramref name="from"/> along <paramref name="direction"/> first meets a box,
    /// if it does within <paramref name="reach"/>. A line starting inside the box meets it at once.
    /// </summary>
    /// <param name="normal">The face it went in by, or backwards along the line if it started inside.</param>
    public static bool Meets(Vector3 from, Vector3 direction, float reach, Vector3 min, Vector3 max, out float distance, out Vector3 normal)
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

    /// <summary>Whether the line from <paramref name="start"/> to <paramref name="end"/> passes through the box at all.</summary>
    public static bool Crosses(Vector3 start, Vector3 end, Vector3 min, Vector3 max)
    {
        Vector3 way = end - start;
        float length = way.Length();
        return length < 1e-6f
            ? start.X >= min.X && start.X <= max.X && start.Y >= min.Y && start.Y <= max.Y && start.Z >= min.Z && start.Z <= max.Z
            : Meets(start, way / length, length, min, max, out _, out _);
    }
}
