using System;
using UnityEngine;

namespace Spacewars.Input
{
    public sealed class PadGroupCameraPan
    {
        private const float SnapDistanceInScreens = 2f;
        private const float PanSeconds = .18f;
        private Vector3 displacement, applied;
        private float duration, elapsed;

        public void Start(Camera camera, Vector3 center, Vector3 offset)
        {
            var projected = camera.transform.InverseTransformDirection(offset);
            float halfHeight = camera.orthographic ? camera.orthographicSize
                : camera.transform.InverseTransformPoint(center).z * Mathf.Tan(camera.fieldOfView * .5f * Mathf.Deg2Rad);
            float distanceInScreens = Mathf.Max(Mathf.Abs(projected.x) / (2 * halfHeight * camera.aspect),
                Mathf.Abs(projected.y) / (2 * halfHeight));
            duration = distanceInScreens > SnapDistanceInScreens &&
                !Mathf.Approximately(distanceInScreens, SnapDistanceInScreens) ? 0 : PanSeconds;
            displacement = offset;
            applied = Vector3.zero;
            elapsed = 0;
        }

        public Vector3 Advance(float deltaTime)
        {
            if (applied.Equals(displacement)) return Vector3.zero;
            // A frame hitch before the press must not consume the visible start of the pan.
            elapsed += elapsed == 0 ? Mathf.Min(deltaTime, 1f / 60) : deltaTime;
            float remaining = duration > 0 ? 1 - Mathf.Clamp01(elapsed / duration) : 0;
            var next = displacement * (1 - remaining * remaining * remaining);
            var step = next - applied;
            applied = next;
            return step;
        }

        public void Cancel() => applied = displacement;
    }

    // Projection geometry is frozen from BattleRenderer.makeCamera, not a new
    // gameplay tuning profile. Zoom/clamp/home values use source Balance Lab metadata.
    public sealed class OfflinePadCamera
    {
        public double X{get;private set;} public double Z{get;private set;} public double Zoom{get;private set;}
        private readonly double homeX,homeZ,homeZoom;
        public float YawDegrees{get;private set;}
        public OfflinePadCamera(double x,double z,NativeLocalInputProfile profile){X=homeX=x;Z=homeZ=z;Zoom=homeZoom=profile.cameraDefaultZoom;}
        public void Focus(double x,double z){X=x;Z=z;}
        public void AdjustZoom(double delta,NativeLocalInputProfile profile){Zoom=Math.Clamp(Zoom+delta,profile.cameraMinZoom,profile.cameraMaxZoom);}
        public void Rotate(float degrees){YawDegrees=Mathf.Repeat(YawDegrees+degrees,360);}
        public void Reset(){X=homeX;Z=homeZ;Zoom=homeZoom;YawDegrees=0;}
        public void Apply(Camera camera)
        {
            camera.orthographic=false;camera.fieldOfView=48;camera.nearClipPlane=.1f;camera.farClipPlane=700;
            var pivot=new Vector3((float)X,0,(float)Z);
            var offset=Quaternion.AngleAxis(YawDegrees,Vector3.up)*new Vector3(0,(float)(Zoom*1.35),(float)(-Zoom*.72));
            camera.transform.SetPositionAndRotation(pivot+offset,Quaternion.LookRotation(-offset,Vector3.up));
        }
        public static Vector3 ProjectViewport(Camera camera,Vector3 point){var p=camera.WorldToViewportPoint(point);return new Vector3(1-p.x,p.y,p.z);}
        public static Vector3 ProjectScreen(Camera camera,Vector3 point){var p=ProjectViewport(camera,point);var r=camera.pixelRect;return new Vector3(r.x+p.x*r.width,r.y+p.y*r.height,p.z);}
        public static Ray ScreenRay(Camera camera,Vector2 point){var r=camera.pixelRect;return camera.ViewportPointToRay(new Vector3(1-(point.x-r.x)/r.width,(point.y-r.y)/r.height,0));}
        public static float PixelsPerMeter(Camera camera,Vector3 point)
        {
            var a=camera.WorldToScreenPoint(point);var b=camera.WorldToScreenPoint(point+camera.transform.right);
            return Vector2.Distance(new Vector2(a.x,a.y),new Vector2(b.x,b.y));
        }
    }
}
