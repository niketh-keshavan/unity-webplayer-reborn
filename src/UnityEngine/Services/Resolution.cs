// UnityEngine shim: Resolution struct (width, height, refreshRate).
namespace UnityEngine
{
    public struct Resolution
    {
        public int width { get; set; }
        public int height { get; set; }
        public int refreshRate { get; set; }

        public override string ToString()
        {
            return width + " x " + height + " @ " + refreshRate + "Hz";
        }
    }
}
