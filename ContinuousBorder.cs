using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SoftUI
{
    public sealed class ContinuousBorder : Border
    {
        StreamGeometry outline;
        Size lastSize;
        double lastRadius, lastStroke;

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight, stroke = BorderThickness.Left;
            if (w <= stroke || h <= stroke) return;
            double inset = stroke / 2;
            double radius = Math.Min(Math.Max(0, CornerRadius.TopLeft - inset), (Math.Min(w,h) - stroke)/2);
            if (outline == null || RenderSize != lastSize || radius != lastRadius || stroke != lastStroke) {
                outline = Trace(inset, inset, w-inset, h-inset, radius);
                lastSize = RenderSize; lastRadius = radius; lastStroke = stroke;
            }
            dc.DrawGeometry(Background, stroke > 0 && BorderBrush != null ? new Pen(BorderBrush,stroke) : null, outline);
        }

        internal Geometry ContentOutline()
        {
            double w=ActualWidth,h=ActualHeight;
            if(w<=0 || h<=0)return Geometry.Empty;
            return Trace(0,0,w,h,Math.Min(CornerRadius.TopLeft,Math.Min(w,h)/2));
        }

        static StreamGeometry Trace(double l,double t,double r,double b,double d)
        {
            var path = new StreamGeometry();
            using(var c = path.Open()) {
                c.BeginFigure(new Point(l+d,t),true,true);
                c.LineTo(new Point(r-d,t),true,false); Bend(c,r,t,r,t+d);
                c.LineTo(new Point(r,b-d),true,false); Bend(c,r,b,r-d,b);
                c.LineTo(new Point(l+d,b),true,false); Bend(c,l,b,l,b-d);
                c.LineTo(new Point(l,t+d),true,false); Bend(c,l,t,l+d,t);
            }
            path.Freeze(); return path;
        }
        static void Bend(StreamGeometryContext c,double x,double y,double endX,double endY)
        {
            Point corner = new Point(x,y);
            Vector outgoing = new Vector(endX-x,endY-y);
            Vector incoming = new Vector(-outgoing.Y,outgoing.X);
            // Straight tangents at the ends; the mirrored halves match through the second derivative.
            c.BezierTo(corner+.88*incoming,corner+.44*incoming,corner+.22*(incoming+outgoing),true,true);
            c.BezierTo(corner+.44*outgoing,corner+.88*outgoing,new Point(endX,endY),true,true);
        }
    }
}
