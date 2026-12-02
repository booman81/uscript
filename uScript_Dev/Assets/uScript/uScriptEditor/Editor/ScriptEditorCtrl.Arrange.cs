// Right-click > Arrange Selected: lays out the selected nodes in rows.
//
// Rules:
//  - The leftmost selected action/event node stays where it is (the anchor).
//  - Signals flow left to right; each next node goes to the right, tops aligned, with a small gap.
//  - A second output (a branch) starts a new row below, at the same left edge as the anchor.
//  - Variables, property boxes and List Boxes go in a band just under the row, under the node that uses them.
//  - A Pass that only loops back to a node already placed goes above its row, over the node it returns to.
//  - Unselected nodes and comments are not moved. One Undo step.

using System;
using System.Collections.Generic;
using System.Linq;

using Detox.Drawing;
using Detox.Editor;
using Detox.FlowChart;

namespace Detox.ScriptEditor
{
   public partial class ScriptEditorCtrl
   {
      public const int ArrangeGapX = 16;
      public const int ArrangeGapRows = 40;
      public const int ArrangeGapData = 24;
      public const int ArrangeGapAbove = 20;

      private class ArrangeItem
      {
         public DisplayNode Display;
         public EntityNode Entity;
         public bool IsData;
         public bool AbovePass;
         public int Width, Height;
         public int X, Y;
         public bool Placed;
         public int OrderY, OrderX;
      }

      private void m_MenuArrange_Click(object sender, EventArgs e)
      {
         ArrangeSelected( );
      }

      public void ArrangeSelected( )
      {
         // ---- gather the selection
         var items = new Dictionary<Guid, ArrangeItem>( );

         foreach ( DisplayNode display in SelectedNodes )
         {
            if ( null == display ) continue;
            EntityNode entity = display.EntityNode;
            if ( entity is CommentNode || entity is LinkNode ) continue;

            items[ entity.Guid ] = new ArrangeItem
            {
               Display = display,
               Entity  = entity,
               IsData  = entity is LocalNode || entity is EntityProperty || entity is OwnerConnection,
               Width   = Math.Max( 1, display.Size.Width ),
               Height  = Math.Max( 1, display.Size.Height ),
               OrderX  = entity.Position.X,
               OrderY  = entity.Position.Y
            };
         }

         List<ArrangeItem> signalNodes = items.Values.Where( i => !i.IsData ).ToList( );
         if ( items.Count < 2 || signalNodes.Count == 0 )
         {
            uScriptDebug.Log( "uScript: select at least one action or event node (and what it uses) to arrange.", uScriptDebug.Type.Message );
            return;
         }

         // ---- links between selected nodes
         var next = new Dictionary<Guid, List<Guid>>( );      // signal: node -> nodes it triggers (in output order)
         var incoming = new HashSet<Guid>( );                  // signal nodes triggered by another selected node
         var dataUsers = new Dictionary<Guid, List<Guid>>( );  // data node -> signal nodes that use it

         foreach ( LinkNode link in m_ScriptEditor.Links )
         {
            ArrangeItem from, to;
            if ( !items.TryGetValue( link.Source.Guid, out from ) || !items.TryGetValue( link.Destination.Guid, out to ) ) continue;

            if ( !from.IsData && !to.IsData )
            {
               if ( !next.ContainsKey( from.Entity.Guid ) ) next[ from.Entity.Guid ] = new List<Guid>( );
               if ( !next[ from.Entity.Guid ].Contains( to.Entity.Guid ) ) next[ from.Entity.Guid ].Add( to.Entity.Guid );
               if ( from != to ) incoming.Add( to.Entity.Guid );
            }
            else if ( from.IsData != to.IsData )
            {
               ArrangeItem data = from.IsData ? from : to;
               ArrangeItem user = from.IsData ? to : from;
               if ( !dataUsers.ContainsKey( data.Entity.Guid ) ) dataUsers[ data.Entity.Guid ] = new List<Guid>( );
               if ( !dataUsers[ data.Entity.Guid ].Contains( user.Entity.Guid ) ) dataUsers[ data.Entity.Guid ].Add( user.Entity.Guid );
            }
         }

         // branches in the order their targets were on the canvas (top first)
         foreach ( List<Guid> targets in next.Values )
         {
            targets.Sort( (a, b) => items[a].OrderY != items[b].OrderY ? items[a].OrderY.CompareTo( items[b].OrderY ) : items[a].OrderX.CompareTo( items[b].OrderX ) );
         }

         // ---- anchor and row starts
         ArrangeItem anchor = signalNodes.OrderBy( i => i.OrderX ).ThenBy( i => i.OrderY ).First( );
         int left = anchor.OrderX;
         int top  = anchor.OrderY;

         var starts = new List<ArrangeItem>( );
         starts.Add( anchor );
         starts.AddRange( signalNodes.Where( i => i != anchor && !incoming.Contains( i.Entity.Guid ) ).OrderBy( i => i.OrderY ).ThenBy( i => i.OrderX ) );

         // ---- build rows: follow the first unplaced output to the right; other outputs start new rows
         var rows = new List<List<ArrangeItem>>( );
         var aboveOf = new Dictionary<ArrangeItem, ArrangeItem>( );   // loop-back Pass -> node it returns to
         var queue = new List<ArrangeItem>( starts );
         var queued = new HashSet<ArrangeItem>( starts );

         while ( true )
         {
            ArrangeItem start = queue.FirstOrDefault( i => !i.Placed );
            if ( null == start )
            {
               // signal nodes not reached from any start (for example parts of a loop)
               start = signalNodes.Where( i => !i.Placed ).OrderBy( i => i.OrderY ).ThenBy( i => i.OrderX ).FirstOrDefault( );
               if ( null == start ) break;
            }

            var row = new List<ArrangeItem>( );
            ArrangeItem current = start;

            while ( null != current && !current.Placed )
            {
               current.Placed = true;
               row.Add( current );

               ArrangeItem following = null;
               List<Guid> targets;
               if ( next.TryGetValue( current.Entity.Guid, out targets ) )
               {
                  foreach ( Guid guid in targets )
                  {
                     ArrangeItem target = items[ guid ];
                     if ( target.Placed ) continue;

                     if ( null == following )
                     {
                        following = target;
                     }
                     else if ( !queued.Contains( target ) )
                     {
                        queue.Add( target );
                        queued.Add( target );
                     }
                  }
               }

               // a Pass whose outputs only go back to placed nodes: put it above the node it returns to
               if ( null != following && IsLoopBackPass( following, next, items ) )
               {
                  following.Placed = true;
                  following.AbovePass = true;
                  aboveOf[ following ] = items[ next[ following.Entity.Guid ][0] ];
                  following = null;
               }

               current = following;
            }

            if ( row.Count > 0 ) rows.Add( row );
         }

         // ---- positions
         var used = new HashSet<ArrangeItem>( );
         var dataPlaced = new HashSet<Guid>( );
         int y = top;

         foreach ( List<ArrangeItem> row in rows )
         {
            // room above the row for loop-back Pass nodes that return into it
            List<ArrangeItem> above = aboveOf.Where( p => row.Contains( p.Value ) ).Select( p => p.Key ).ToList( );
            if ( above.Count > 0 && row != rows[0] )
            {
               y += above.Max( a => a.Height ) + ArrangeGapAbove;
            }

            int x = left;
            int rowHeight = 0;
            foreach ( ArrangeItem item in row )
            {
               item.X = x;
               item.Y = y;
               x += item.Width + ArrangeGapX;
               rowHeight = Math.Max( rowHeight, item.Height );
               used.Add( item );
            }

            int aboveX = int.MinValue;
            foreach ( ArrangeItem pass in above.OrderBy( a => aboveOf[a].X ) )
            {
               pass.X = Math.Max( aboveOf[pass].X, aboveX );
               pass.Y = y - pass.Height - ArrangeGapAbove;
               aboveX = pass.X + pass.Width + ArrangeGapX;
               used.Add( pass );
            }

            // data band under the row
            int bandY = y + rowHeight + ArrangeGapData;
            int bandX = int.MinValue;
            int bandHeight = 0;

            foreach ( ArrangeItem user in row )
            {
               int underX = user.X;

               foreach ( var pair in dataUsers.OrderBy( d => items[d.Key].OrderX ) )
               {
                  if ( dataPlaced.Contains( pair.Key ) || !pair.Value.Contains( user.Entity.Guid ) ) continue;

                  ArrangeItem data = items[ pair.Key ];
                  data.X = Math.Max( underX, bandX );
                  data.Y = bandY;
                  bandX = data.X + data.Width + ArrangeGapX;
                  underX = bandX;
                  bandHeight = Math.Max( bandHeight, data.Height );
                  dataPlaced.Add( pair.Key );
                  used.Add( data );
               }
            }

            y = (bandHeight > 0 ? bandY + bandHeight : y + rowHeight) + ArrangeGapRows;
         }

         // data that no arranged node uses: one band at the end
         int restX = left;
         foreach ( ArrangeItem data in items.Values.Where( i => i.IsData && !used.Contains( i ) ).OrderBy( i => i.OrderX ) )
         {
            data.X = restX;
            data.Y = y;
            restX += data.Width + ArrangeGapX;
            used.Add( data );
         }

         // ---- apply as one undo step
         Patch.Batch batchPatch = new Patch.Batch( "Arrange Selected" );
         var guidsToSelect = new List<Guid>( );

         foreach ( ArrangeItem item in used )
         {
            Point position = new Point( Snap( item.X ), Snap( item.Y ) );
            guidsToSelect.Add( item.Entity.Guid );
            if ( position.X == item.Entity.Position.X && position.Y == item.Entity.Position.Y ) continue;

            EntityNode oldNode = item.Entity.Copy( true );
            EntityNode entityNode = item.Entity;
            entityNode.Position = position;
            m_ScriptEditor.AddNode( entityNode );

            batchPatch.Add( new Patch.EntityNode( "", oldNode, entityNode.Copy( true ) ) );
         }

         if ( batchPatch.HasPatches )
         {
            uScript.Instance.RegisterUndo( batchPatch );
            PatchDisplay( batchPatch, guidsToSelect, true );
         }
      }

      private static bool IsLoopBackPass( ArrangeItem item, Dictionary<Guid, List<Guid>> next, Dictionary<Guid, ArrangeItem> items )
      {
         LogicNode? logic = item.Entity is LogicNode ? (LogicNode?) item.Entity : null;
         if ( null == logic || logic.Value.Type != "uScriptAct_Passthrough" ) return false;

         List<Guid> targets;
         if ( !next.TryGetValue( item.Entity.Guid, out targets ) || targets.Count == 0 ) return false;

         return targets.All( g => items[g].Placed );
      }

      private static int Snap( int value )
      {
         if ( !Preferences.GridSnap || Preferences.GridSize <= 1 ) return value;
         int size = Preferences.GridSize;
         return (int) Math.Round( value / (double) size ) * size;
      }
   }
}
