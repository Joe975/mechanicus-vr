using System;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        void SettingsClick(GuideAction action)
        {
            var cfg = plugin.Config;
            object Read(HeadsetSettings.Option o) => cfg[o.Section,o.Key].BoxedValue;
            if (action == GuideAction.Settings) settings = new HeadsetSettings(Read);
            else if (action == GuideAction.Discard) settings = null;
            else if (action == GuideAction.Save)
            {
                bool auto = cfg.SaveOnConfigSet;
                try
                {
                    cfg.SaveOnConfigSet = false;
                    if (settings.Commit(Read,(o,v) => cfg[o.Section,o.Key].BoxedValue = v,cfg.Save))
                        settings = null;
                }
                catch (Exception e)
                {
                    settings.Error = "Save failed   Check config";
                    plugin.Log.LogWarning("Cannot save headset settings: " + e.Message);
                }
                finally { cfg.SaveOnConfigSet = auto; }
            }
            else settings.Edit(action);

            if (plugin.RunDir == null) return;
            var record = new JsonLine().Str("kind","vr-settings").Str("action",action.ToString())
                .Str("page",settings == null ? "Guide" : settings.Page.ToString());
            if (settings != null)
            {
                record.Bool("modified",settings.Modified).Str("error",settings.Error);
                if (action >= GuideAction.Less0)
                {
                    int row = (action-GuideAction.Less0)/2;
                    record.Str("key",settings.Row(row).Key).Str("value",settings.Label(row));
                }
            }
            plugin.Records.Write(record);
        }

        void DrawGuideButton(GuideRect rect, GuideAction action, string title, bool labels, bool selected = false)
        {
            bool hover = guide.Frame.Left == action || guide.Frame.Right == action;
            bool pressedHere = guide.Press != 0 && guide.Origin == action;
            if (!labels)
            {
                GuideBox(rect,pressedHere ? guideGold : hover ? guideTeal : guideLine);
                if (selected && !hover)
                    GuideBox(new GuideRect(rect.X,rect.Y+rect.H*.92f,rect.W,rect.H*.08f),guideTeal);
                return;
            }
            var inset = new GuideRect(rect.X+rect.W*.07f,rect.Y+rect.H*.30f,rect.W*.86f,rect.H*.40f);
            GuideText(inset,title,hover ? guidePaper : selected ? guideTeal : guideInk,true);
        }

        void SettingsCard(GuideLayout g, bool labels)
        {
            var s = settings;
            void Button(GuideAction a,string text,bool selected = false) =>
                DrawGuideButton(s.Button(g,a),a,text,labels,selected);
            void Note(int y,string text) => GuideText(g.Rect(80,y,258,21),text,guideInk,true);

            if (!labels)
            {
                GuideBox(g.Rect(40,24,1200,672),guideLine);
                GuideBox(g.Rect(44,28,1192,664),guidePaper);
                GuideBox(g.Rect(44,28,1192,6),guideTeal);
                GuideBox(g.Rect(362,233,2,421),guideLine);
            }
            else
            {
                GuideText(g.Rect(80,55,600,32),"VR SETTINGS",guideInk);
                GuideText(g.Rect(80,98,640,19),s.Error ?? (s.Modified ? "Unsaved changes" :
                    "Changes apply in battle after Save"),s.Error != null || s.Modified ? guideGold : guideTeal);
            }
            Button(GuideAction.Discard,"Discard");
            Button(GuideAction.Save,"Save",s.Modified);
            Button(GuideAction.View,"View",s.Page == GuideAction.View);
            Button(GuideAction.Controls,"Controls",s.Page == GuideAction.Controls);
            Button(GuideAction.Hud,"HUD",s.Page == GuideAction.Hud);
            Button(GuideAction.Hands,"Hands",s.Page == GuideAction.Hands);
            Button(GuideAction.Undo,"Undo all");

            if (s.Page == GuideAction.View)
            {
                if (!labels) DrawTableDiagram(g,s);
                Button(GuideAction.Flat,"Flat");
                Button(GuideAction.Seated,"Seated");
                Button(GuideAction.Steep,"Steep");
                Button(GuideAction.Raised,"Raised");
            }
            else if (labels)
            {
                if (s.Page == GuideAction.Controls)
                {
                    Note(250,"Steady aim");
                    Note(286,"with more ms");
                    Note(360,"Turn speed");
                    Note(396,"only applies");
                    Note(432,"in smooth mode");
                }
                else if (s.Page == GuideAction.Hud)
                {
                    Note(248,"Sample label");
                    float h = Mathf.Clamp(26*s.LabelSize,10,52);
                    GuideText(g.Rect(80,322-h/2,258,h),"UNIT",guideTeal,true);
                    Note(405,"Reset clears");
                    Note(441,"saved positions");
                    Note(477,"only on Save");
                }
                else
                {
                    Note(250,"Laser dot");
                    Note(286,"changes here");
                    Note(360,"Drop requires");
                    Note(396,"pickup and");
                    Note(432,"a free turn");
                }
            }

            for (int i=0;i<HeadsetSettings.Rows;i++)
            {
                int y = 233 + 87*i;
                if (labels)
                    GuideText(g.Rect(395,y+20,440,28),s.Row(i).Label,s.Changed(i) ? guideGold : guideInk);
                var minus = GuideAction.Less0 + i*2;
                if (s.Row(i).Toggle)
                {
                    string title = s.Row(i).Layout ? (s.Changed(i) ? "Restore" :
                        s.Label(i) == "Default" ? "Default" : "Reset") : s.Label(i);
                    Button(minus+1,title,s.Changed(i));
                }
                else
                {
                    Button(minus,"-");
                    Button(minus+1,"+");
                    if (labels) GuideText(g.Rect(953,y+21,149,26),s.Label(i),guideTeal,true);
                }
            }
        }

        // Side elevation. The eye stays fixed as the board moves and tilts.
        void DrawTableDiagram(GuideLayout g, HeadsetSettings s)
        {
            float angle = Mathf.Clamp(s.Tilt,0,55) * Mathf.Deg2Rad;
            float dx = Mathf.Cos(angle), dy = -Mathf.Sin(angle);
            float cx = 126 + Mathf.Clamp(s.Reach,.3f,1.3f)*102;
            float cy = 224 + Mathf.Clamp(s.Drop,.2f,.9f)*86;
            float span = Mathf.Clamp(s.Scale > 0 ? 10.5f/s.Scale : 1,.5f,2)*34;
            GuideBox(g.Rect(80,221,258,110),guideLine);
            GuideBox(g.Rect(91,231,12,12),guideGold);
            for (int i=-12;i<=12;i++)
                GuideBox(g.Rect(cx+dx*span*i/12-3,cy+dy*span*i/12-3,6,6),guideTeal);
            GuideBox(g.Rect(cx-5,cy-5,10,10),guideInk);
        }
    }
}
