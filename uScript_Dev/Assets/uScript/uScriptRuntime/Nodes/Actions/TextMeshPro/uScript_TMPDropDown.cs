#if USCRIPT_TEXTMESHPRO
// uScript Event Node
// TextMeshPro version of "UI DropDown Events" (only compiled when TextMeshPro is installed)

using UnityEngine;
using TMPro;

[NodePath("Events/UI Events")]

[NodeCopyright("Copyright 2026 uScript contributors (MIT)")]
[NodeToolTip("Fires an event signal when an item is selected in a TextMeshPro drop-down.")]
[NodeAuthor("uScript contributors", "https://github.com/booman81/uscript")]
[NodeHelp("https://github.com/booman81/uscript")]

[FriendlyName("UI TMP DropDown Events", "Fires an event signal when the Instance TextMeshPro drop-down (TMP_Dropdown) gets an item selected.")]
public class uScript_TMPDropDown : uScriptEvent
{
   public delegate void uScriptEventHandler(object sender, DropDownEventArgs args);

   public class DropDownEventArgs : System.EventArgs
   {
      [FriendlyName("Selected Index")]
      public int SelectedIndex { get; set; }

      [FriendlyName("Selected Text")]
      public string SelectedText { get; set; }

      public DropDownEventArgs(int selectedIndex, string selectedText)
      {
         SelectedIndex = selectedIndex;
         SelectedText = selectedText;
      }
   }

   [FriendlyName("On Item Selected")]
   public event uScriptEventHandler OnItemSelected;

   private TMP_Dropdown m_DropDown;

   public void Start()
   {
      m_DropDown = GetComponent<TMP_Dropdown>();
      if (m_DropDown == null) return;
      m_DropDown.onValueChanged.RemoveListener(HandleValueChanged);
      m_DropDown.onValueChanged.AddListener(HandleValueChanged);
   }

   public void OnDestroy()
   {
      if (m_DropDown != null) m_DropDown.onValueChanged.RemoveListener(HandleValueChanged);
   }

   private void HandleValueChanged(int index)
   {
      string text = "";
      if (m_DropDown != null && index >= 0 && index < m_DropDown.options.Count) text = m_DropDown.options[index].text;
      if (OnItemSelected != null) OnItemSelected(this, new DropDownEventArgs(index, text));
   }
}

#endif
