// Text edits on the open graph: the uScript text format (see uScriptTextGraph) plus lines that change nodes
// already in the graph. Used by the uscript_edit_graph MCP tool; one Undo step per edit.
//
// Nodes already in the graph are written as #number (the number from View > Show Node Numbers,
// the same as in the generated code and in uscript_read_graph).
//
//    node 1 uScriptAct_Delay "Delay" @ 0,0          new nodes, as in Paste Text Nodes
//       Duration = "2"
//    link 1.AfterDelay -> #144.In                    links may use new ids and #numbers
//    unlink #12.Out -> #40.In                        removes a link
//    set #144 Duration = "5"                         changes a typed-in value
//    move #144 @ 33100,36800                         moves a node (graph position)
//    delete #144                                     deletes a node and its links
//
// New nodes keep their positions relative to each other. The group's top-left corner goes to the given point,
// or, with no point, under the lowest node in the graph.

using System;
using System.Collections.Generic;

using Detox.Drawing;

namespace Detox.ScriptEditor
{
   public partial class ScriptEditorCtrl
   {
      public class TextEditResult
      {
         /// <summary>What was done, one line each.</summary>
         public readonly List<string> Done = new List<string>();

         /// <summary>Lines that could not be done, with the reason.</summary>
         public readonly List<string> Problems = new List<string>();

         /// <summary>The graph number of every node made from the text, by its id in the text (window order).</summary>
         public readonly Dictionary<string, int> NewNumbers = new Dictionary<string, int>();

         /// <summary>The Guid of every node made from the text, by its id in the text.</summary>
         public readonly Dictionary<string, Guid> NewGuids = new Dictionary<string, Guid>();

         public bool Changed;
         public bool NumbersShifted;
      }

      private static readonly string[] EditKinds = { "set", "move", "delete", "unlink" };

      /// <summary>
      /// Applies a text edit to this graph. types: a script with up-to-date node and component lists
      /// (new nodes are looked up there). atPoint: where the new nodes' top-left corner goes; Point.Empty = under the graph.
      /// </summary>
      public TextEditResult ApplyTextEdit(string text, ScriptEditor types, Point atPoint)
      {
         return ApplyTextEdit(text, types, atPoint, null);
      }

      /// <summary>
      /// numbering: the node Guids in the order that gives #numbers (the saved file's order, as uscript_read_graph
      /// and the generated code number them). Null: the window's own order.
      /// </summary>
      public TextEditResult ApplyTextEdit(string text, ScriptEditor types, Point atPoint, Guid[] numbering)
      {
         var result = new TextEditResult();
         if (string.IsNullOrEmpty(text))
         {
            result.Problems.Add("The text is empty.");
            return result;
         }

         EntityNode[] before = m_ScriptEditor.DirectEntityNodes;
         if (null != numbering)
         {
            var ordered = new List<EntityNode>();
            foreach (Guid guid in numbering)
            {
               EntityNode node = m_ScriptEditor.GetNode(guid);
               if (null == node)
               {
                  result.Problems.Add("The graph in the uScript window does not match its file (unsaved changes?). Nothing was changed.");
                  return result;
               }

               ordered.Add(node);
            }

            before = ordered.ToArray();
         }
         var batch = new Patch.Batch("Text Edit");
         int changes = 0;

         // edit lines are handled here; the rest (new nodes and links) by uScriptTextGraph.Read
         string[] lines = text.Replace("\r", "").Split('\n');
         var editLines = new List<KeyValuePair<int, string>>();
         var nodeText = new System.Text.StringBuilder();

         for (int n = 0; n < lines.Length; n++)
         {
            string line = lines[n].Trim();
            string first = line.Split(' ')[0].ToLowerInvariant();
            if (Array.IndexOf(EditKinds, first) >= 0)
            {
               editLines.Add(new KeyValuePair<int, string>(n + 1, line));
               nodeText.AppendLine("");
            }
            else
            {
               nodeText.AppendLine(lines[n]);
            }
         }

         // ----- new nodes and the links between them

         var warnings = new List<string>();
         var ids = new Dictionary<string, Guid>();
         var deferred = new List<KeyValuePair<int, string>>();
         ScriptEditor chunk = uScriptTextGraph.Read(nodeText.ToString(), types, warnings, ids, deferred);
         result.Problems.AddRange(warnings);

         if (null != chunk)
         {
            Point corner = TextEditTopLeft(chunk);
            Point target = atPoint != Point.Empty ? atPoint : TextEditFreeSpot(before);
            int dx = target.X - corner.X, dy = target.Y - corner.Y;
            int added = 0;

            foreach (EntityNode node in chunk.EntityNodes)
            {
               if (node is LinkNode) continue;
               EntityNode placed = node;
               placed.Position = new Point(node.Position.X + dx, node.Position.Y + dy);
               m_ScriptEditor.AddNode(placed);
               batch.Add(new Patch.EntityNode("", null, placed.Copy(true)));
               added++;
            }

            int linked = 0;
            foreach (LinkNode link in chunk.Links)
            {
               m_ScriptEditor.AddNode(link);
               batch.Add(new Patch.EntityNode("", null, link.Copy(true)));
               linked++;
            }

            changes += added + linked;
            result.Done.Add("Added " + added + " node(s) and " + linked + " link(s) between them, top-left at " + target.X + "," + target.Y + ".");
         }

         // ----- set, move, delete, unlink (before the new links, so a link can replace one removed here)

         foreach (KeyValuePair<int, string> pair in editLines)
         {
            string problem = null;
            List<string> words = uScriptTextGraph.Split(pair.Value);
            string kind = words[0].ToLowerInvariant();
            string label = "Line " + pair.Key + ": ";

            try
            {
               if (kind == "unlink")
               {
                  LinkNode wanted;
                  if (!TextEditMakeLink(pair.Value.Substring(6), before, ids, out wanted, out problem))
                  {
                     result.Problems.Add(label + problem);
                     continue;
                  }

                  bool removed = false;
                  foreach (LinkNode link in m_ScriptEditor.Links)
                  {
                     if (link.Source.Guid != wanted.Source.Guid || link.Destination.Guid != wanted.Destination.Guid) continue;
                     if (link.Source.Anchor != wanted.Source.Anchor || link.Destination.Anchor != wanted.Destination.Anchor) continue;

                     m_ScriptEditor.RemoveNode(link);
                     batch.Add(new Patch.EntityNode("", link, null));
                     removed = true;
                     changes++;
                     break;
                  }

                  if (removed) result.Done.Add(label + "removed the link " + TextEditDescribe(wanted, before, ids) + ".");
                  else result.Problems.Add(label + "there is no such link.");
                  continue;
               }

               EntityNode node;
               if (words.Count < 2 || !TextEditExisting(words[1], before, out node, out problem))
               {
                  result.Problems.Add(label + (problem ?? "write the node as #number, for example: " + kind + " #144"));
                  continue;
               }

               string name = "#" + words[1].TrimStart('#') + " (" + TextEditNodeLabel(node) + ")";

               if (kind == "delete")
               {
                  BatchPatchLinks(batch, node.Guid);
                  m_ScriptEditor.RemoveNode(node);
                  batch.Add(new Patch.EntityNode("", node, null));
                  changes++;
                  result.NumbersShifted = true;
                  result.Done.Add(label + "deleted " + name + " and its links.");
                  continue;
               }

               EntityNode old = node.Copy(true);

               if (kind == "move")
               {
                  Point position;
                  if (!uScriptTextGraph.TakePosition(words, out position))
                  {
                     result.Problems.Add(label + "write the position as @ x,y, for example: move #144 @ 33100,36800");
                     continue;
                  }

                  node.Position = position;
               }
               else // set
               {
                  int equals = words.IndexOf("=");
                  if (equals < 3 || equals + 1 >= words.Count)
                  {
                     result.Problems.Add(label + "write it as: set #144 Name = \"value\"");
                     continue;
                  }

                  // a name of several words may be written without quotes: set #12 Signal Name = "Go"
                  string valueName = string.Join(" ", words.GetRange(2, equals - 2).ToArray());
                  words = new List<string> { words[0], words[1], valueName, "=", words[equals + 1] };

                  if (!uScriptTextGraph.SetValue(ref node, words[2], words[4]))
                  {
                     result.Problems.Add(label + name + " has no value called \"" + words[2] + "\".");
                     continue;
                  }
               }

               m_ScriptEditor.AddNode(node);
               batch.Add(new Patch.EntityNode("", old, node.Copy(true)));
               changes++;
               result.Done.Add(label + (kind == "move" ? "moved " + name + " to " + node.Position.X + "," + node.Position.Y : "set " + words[2] + " = \"" + words[4] + "\" on " + name) + ".");
            }
            catch (Exception e)
            {
               result.Problems.Add(label + e.Message);
            }
         }

         // ----- links that use #numbers

         foreach (KeyValuePair<int, string> pair in deferred)
         {
            string problem;
            LinkNode link;
            if (!TextEditMakeLink(pair.Value.Substring(4), before, ids, out link, out problem))
            {
               result.Problems.Add("Line " + pair.Key + ": " + problem);
               continue;
            }

            string reason;
            if (!m_ScriptEditor.VerifyLink(link, out reason))
            {
               result.Problems.Add("Line " + pair.Key + ": link not made: " + reason + TextEditLinkHint(link, reason));
               continue;
            }

            m_ScriptEditor.AddNode(link);
            batch.Add(new Patch.EntityNode("", null, link.Copy(true)));
            changes++;
            result.Done.Add("Line " + pair.Key + ": linked " + TextEditDescribe(link, before, ids) + ".");
         }

         if (changes > 0)
         {
            m_Dirty = true;
            result.Changed = true;
            uScript.Instance.RegisterUndo(batch);
            PatchDisplay(batch);
            RebuildNodeNumbers();

            foreach (KeyValuePair<string, Guid> pair in ids)
            {
               result.NewGuids[pair.Key] = pair.Value;
               int number = NodeNumber(pair.Value);
               if (number >= 0) result.NewNumbers[pair.Key] = number;
            }
         }

         return result;
      }

      // ------------------------------------------------------------------------------------------- helpers

      /// <summary>A node already in the graph, by "#144" (or "144"), as it is now.</summary>
      private bool TextEditExisting(string word, EntityNode[] before, out EntityNode node, out string problem)
      {
         node = null;
         problem = null;

         int number;
         if (!int.TryParse(word.TrimStart('#'), out number))
         {
            problem = "\"" + word + "\" is not a node number.";
            return false;
         }

         if (number < 0 || number >= before.Length)
         {
            problem = "there is no node #" + number + " (the graph has " + before.Length + " numbers).";
            return false;
         }

         if (before[number] is LinkNode)
         {
            problem = "#" + number + " is a link, not a node.";
            return false;
         }

         node = m_ScriptEditor.GetNode(before[number].Guid);
         if (null == node)
         {
            problem = "#" + number + " was deleted earlier in this edit.";
            return false;
         }

         return true;
      }

      /// <summary>Parses "A.Socket -> B.Socket" where A and B are text ids or #numbers.</summary>
      private bool TextEditMakeLink(string body, EntityNode[] before, Dictionary<string, Guid> ids, out LinkNode link, out string problem)
      {
         link = new LinkNode();
         problem = null;

         int arrow = body.IndexOf("->", StringComparison.Ordinal);
         string fromId, fromSocket, toId, toSocket;
         if (arrow < 0 || !uScriptTextGraph.SplitEnd(body.Substring(0, arrow), out fromId, out fromSocket) ||
             !uScriptTextGraph.SplitEnd(body.Substring(arrow + 2), out toId, out toSocket))
         {
            problem = "write it as: link 1.Out -> #144.In";
            return false;
         }

         EntityNode from, to;
         if (!TextEditEnd(fromId, before, ids, out from, out problem) || !TextEditEnd(toId, before, ids, out to, out problem)) return false;

         link = new LinkNode(from.Guid, uScriptTextGraph.Socket(from, fromSocket), to.Guid, uScriptTextGraph.Socket(to, toSocket));
         return true;
      }

      private bool TextEditEnd(string id, EntityNode[] before, Dictionary<string, Guid> ids, out EntityNode node, out string problem)
      {
         problem = null;
         if (id.StartsWith("#", StringComparison.Ordinal)) return TextEditExisting(id, before, out node, out problem);

         Guid guid;
         node = ids.TryGetValue(id, out guid) ? m_ScriptEditor.GetNode(guid) : null;
         if (null == node) problem = "id " + id + " is not a new node in this text (write #" + id + " for node number " + id + " in the graph).";
         return null != node;
      }

      private string TextEditDescribe(LinkNode link, EntityNode[] before, Dictionary<string, Guid> ids)
      {
         return TextEditNodeName(link.Source.Guid, before, ids) + "." + link.Source.Anchor + " -> " + TextEditNodeName(link.Destination.Guid, before, ids) + "." + link.Destination.Anchor;
      }

      private static string TextEditNodeName(Guid guid, EntityNode[] before, Dictionary<string, Guid> ids)
      {
         for (int i = 0; i < before.Length; i++) if (before[i].Guid == guid) return "#" + i;
         foreach (KeyValuePair<string, Guid> pair in ids) if (pair.Value == guid) return pair.Key;
         return "?";
      }

      private static string TextEditNodeLabel(EntityNode node)
      {
         if (node is LogicNode) return ((LogicNode)node).FriendlyName;
         if (node is LocalNode) return "variable " + ((LocalNode)node).Name.Default;
         if (node is CommentNode) return "comment";
         return node.TypeName;
      }

      /// <summary>A hint for links uScript refuses because the value types differ.</summary>
      private string TextEditLinkHint(LinkNode link, string reason)
      {
         if (string.IsNullOrEmpty(reason) || reason.IndexOf("type", StringComparison.OrdinalIgnoreCase) < 0) return "";
         return " (types differ: put a Convert Variable node between them, uScriptAct_ConvertVariable)";
      }

      private static Point TextEditTopLeft(ScriptEditor chunk)
      {
         int left = int.MaxValue, top = int.MaxValue;
         foreach (EntityNode node in chunk.EntityNodes)
         {
            if (node is LinkNode) continue;
            left = Math.Min(left, node.Position.X);
            top = Math.Min(top, node.Position.Y);
         }

         return left == int.MaxValue ? Point.Empty : new Point(left, top);
      }

      /// <summary>Under the lowest node of the graph, lined up with its leftmost node.</summary>
      private static Point TextEditFreeSpot(EntityNode[] nodes)
      {
         int left = int.MaxValue, bottom = int.MinValue;
         foreach (EntityNode node in nodes)
         {
            if (node is LinkNode) continue;
            left = Math.Min(left, node.Position.X);
            bottom = Math.Max(bottom, node.Position.Y);
         }

         return left == int.MaxValue ? new Point(0, 0) : new Point(left, bottom + 400);
      }
   }
}
