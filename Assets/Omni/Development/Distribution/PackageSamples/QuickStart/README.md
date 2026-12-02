# Omni Quick Start

This sample shows what Omni is for: one scene whose objects sit at very different distances and sizes,
from a 2 m sphere 10 m away to a star-sized sphere one light year away.

1. Open `QuickStart.unity`. The project must use the Universal Render Pipeline.
2. The camera already has a `RadialCamera`. In the standard rendering state the far bodies do not
   draw correctly, because their positions are far outside what a single-precision renderer can hold.
3. In the Scene View guide, select **Show me the Omni overlay**. Open the highlighted Omni Manager
   control and choose **Logarithmic Rendering**. The bodies now draw at their true distances and
   apparent sizes. If all overlays are hidden, turn on **Show Overlays** in the Scene View Overlays menu.
4. Each body has an `Omni/Logical Transform`: its position and scale are exact fixed-point values,
   and the Unity Transform is only a finite proxy for display. After comparing the near and far
   objects, choose **Standard Rendering** in Omni Manager to switch back.

For the large demos (EarthToMoon, SolarSystem and CosmicScale), install Omni Timeline and Omni Experimental matching the Core version, plus Cinemachine. Import `Omni-Demos-<version>.unitypackage` through **Assets > Import Package > Custom Package**. Open the scenes under `Assets/Samples/Omni/<version>/Demos`.
