// uScript Action Node
// Sets the frame rate the game tries to run at.

using UnityEngine;

[NodePath("Actions/Application")]

[NodeCopyright("Copyright 2026 uScript contributors (MIT)")]
[NodeToolTip("Sets the frame rate the game tries to run at (Application.targetFrameRate). -1 or 0 means unlimited.")]
[NodeAuthor("uScript contributors", "https://github.com/booman81/uscript")]
[NodeHelp("https://github.com/booman81/uscript")]

[FriendlyName("Set Frame Rate", "Sets the frame rate the game tries to run at (Application.targetFrameRate).\n\nFrame Rate: frames per second, for example 30 or 60. Use -1 (or 0) for unlimited.\nTurn Off VSync: VSync ignores the frame rate, so it is normally turned off here. With unlimited and VSync off the game runs as fast as it can.\n\nCurrent Frame Rate gives back the frame rate that was set (-1 = unlimited).")]
public class uScriptAct_SetFrameRate : uScriptLogic
{
   public bool Out { get { return true; } }

   public void In(
      [FriendlyName("Frame Rate", "Frames per second, for example 30 or 60. -1 or 0 = unlimited.")]
      [DefaultValue(60)]
      int FrameRate,

      [FriendlyName("Turn Off VSync", "VSync overrides the frame rate, so turn it off for the frame rate to work.")]
      [DefaultValue(true), SocketState(false, false)]
      bool TurnOffVSync,

      [FriendlyName("Current Frame Rate", "The frame rate that is now set. -1 = unlimited.")]
      [SocketState(false, false)]
      out int CurrentFrameRate
      )
   {
      if (TurnOffVSync) QualitySettings.vSyncCount = 0;
      Application.targetFrameRate = FrameRate > 0 ? FrameRate : -1;
      CurrentFrameRate = Application.targetFrameRate;
   }
}
