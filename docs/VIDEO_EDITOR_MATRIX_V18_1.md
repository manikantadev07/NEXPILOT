# NexPilot `v18.1.0` — Video Editor & Platform Capability Matrix

| Editor / Platform | Installed on This PC | Verified Operations | Untested / Awaiting Host | Blockers / Notes |
| :--- | :--- | :--- | :--- | :--- |
| **FFmpeg Local Timeline Engine (`9.1`)** | **Yes** | Rational timeline (`25`/`30`/`30000/1001` DF), Split, Lift, Extract, Insert, Overwrite, Ripple, Roll, Slip, Slide, Handle checks, DirectWrite Telugu title (`#FFFFFF` / `#F5C451` gold), 9:16 reel, FFprobe + blackdetect, FCPXML/MLT export | Real speech noise-print repair, optical-flow stabilization | Fully runnable locally with zero API keys |
| **Blender Video Sequencer (`5.3.1`)** | **Yes** | `sequence_editor.strips` script export, 3D titles + shaped SVG, parametric build (`BuildModel`), targeted `EditPart` (`changedObjects` verified), `.glb` re-import, checkpoint undo | Long multi-shot film render benchmark | Trusted `executor.py` + Live Add-on heartbeat |
| **Adobe Premiere Pro** | No | ExtendScript (`.jsx`) + FCPXML interchange generation, refusal to silently substitute | Live UXP / Cursor Mode editing, Ultra Key, Lumetri, Essential Sound | Awaiting Adobe Premiere Pro installation |
| **DaVinci Resolve** | No | Python helper + FCPXML interchange generation (includes privacy blur specs) | Live Fusion Delta Keyer, Color nodes, Fairlight, Deliver | Awaiting DaVinci Resolve installation |
| **Adobe After Effects** | No | Title composition `.jsx` payload generation | Roto Brush, Keylight, Graph Editor text animators | Awaiting After Effects installation |
| **Canva / VN / CapCut / Filmora / VEGAS / Kdenlive / Shotcut / Avid** | No | FCPXML / MLT XML handoff export & honest unavailable detection | Host UI control / native project execution | Awaiting installed editor or user mobile handoff |
| **Android Native Module (Media3)** | Not present in repo | — | Jetpack Media3 Composition/Transformer, photo picker, optional paired Windows voice remote | No Android module/SDK exists in this Windows WPF repository |

> **Cursor Mode (`VideoCursorController.cs`)**: Default Windows 6-step loop (`Observe -> Locate -> Verify -> SendInput + #18 Neural Feather Cursor -> Verify State Change -> Idempotent Undo Ledger`) immediately yields on user mouse takeover, focus change, or Stop (`ఆపు`), and refuses login/payment/elevation/password windows.
