"""Camera poses for native weapon previews. Author: AAmistAI."""
import math
from mathutils import Quaternion, Vector


def pose_rotation(pose):
    if len(pose) != 3 or not all(math.isfinite(a) and abs(a) <= 360 for a in pose):
        raise ValueError('Invalid weapon preview angles')
    yaw, pitch, roll = map(math.radians, pose)
    front = Vector((0, 1, 0)).to_track_quat('Z', 'Y')
    # Explicit pitch keeps screen up stable even when looking straight down.
    return (Quaternion((0, 0, 1), -yaw) @ Quaternion((1, 0, 0), pitch)
            @ front @ Quaternion((0, 0, 1), roll))
