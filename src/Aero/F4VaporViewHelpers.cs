using UnityEngine;

namespace F4PhantomMod
{
    internal sealed class F4VaporViewFade : MonoBehaviour
    {
        internal F4VaporSurface Surface;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

        private void OnWillRenderObject()
        {
            if (Surface != null && Camera.current != null)
            {
                Surface.ApplyView(Camera.current, block);
            }
        }
    }

    internal sealed class F4IntakeVaporViewFade : MonoBehaviour
    {
        internal F4IntakeVaporSurface Surface;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

        private void OnWillRenderObject()
        {
            if (Surface != null && Camera.current != null)
            {
                Surface.ApplyView(Camera.current, block);
            }
        }
    }

    internal sealed class F4WingVolumeView : MonoBehaviour
    {
        internal F4WingVaporVolume Volume;

        private void OnWillRenderObject()
        {
            Volume?.ApplyView();
        }
    }
}
