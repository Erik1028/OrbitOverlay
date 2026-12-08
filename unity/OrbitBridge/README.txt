OrbitOverlay's Unity bridge
===========================

Tells OrbitOverlay on this PC what the VRChat SDK is doing in a Unity project: a build started, done or failed; an upload's
progress, done or failed. The watch's Unity widget shows it, and a card comes in VR (OrbitOverlay: src/Sys/UnityLink.cs).

Install: copy this OrbitBridge folder into the project's Assets folder (Assets/OrbitBridge/Editor/...). Unity compiles it by
itself. It needs the VRChat SDK 3.4 or later (worlds or avatars); in a project without the SDK it compiles to nothing.

What it does: listens to the SDK's own public builder events (IVRCSdkBuilderApi) and sends one small JSON per step over UDP to
127.0.0.1:42070 - this PC only, nothing leaves it, nothing is read back. It changes nothing in the project and adds no menu.

Remove: delete Assets/OrbitBridge.
