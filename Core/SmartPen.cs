using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace ZoneShot.Core
{
    public enum PenShape { Freehand, Line, Rectangle, Ellipse, Triangle }

    // Reconnaissance géométrique locale : pas de service réseau ni de modèle à charger.
    // Échantillonnage par distance pour que la vitesse de la souris ne change pas le résultat.
    public static class SmartPen
    {
        public static Geometry Create(IReadOnlyList<Point> input, bool recognize, out PenShape shape)
        {
            shape = PenShape.Freehand;
            var points = new List<Point>();
            foreach (Point p in input)
                if (double.IsFinite(p.X) && double.IsFinite(p.Y) &&
                    (points.Count == 0 || (p - points[points.Count - 1]).Length > 0.01)) points.Add(p);
            if (points.Count < 2) return Geometry.Empty;
            var sampled = Resample(points, 96);
            Rect bounds = Bounds(sampled);
            double diagonal = Math.Sqrt(bounds.Width * bounds.Width + bounds.Height * bounds.Height);
            double length = Length(points);
            if (recognize && diagonal >= 14)
            {
                Point first = sampled[0], last = sampled[sampled.Count - 1];
                double chord = (last - first).Length;
                if (chord > diagonal * 0.7 && length / chord < 1.18 &&
                    sampled.Average(p => Distance(p, first, last)) < Math.Max(1.2, diagonal * 0.022) &&
                    sampled.Max(p => Distance(p, first, last)) < Math.Max(3, diagonal * 0.065))
                {
                    shape = PenShape.Line;
                    return new LineGeometry(first, last);
                }
                // Cherche une intention rectangulaire globale, même avec davantage de quatre
                // sommets apparents (tremblements, coins arrondis, raccord imparfait).
                if (bounds.Width >= 12 && bounds.Height >= 12 && chord <= diagonal * 0.32 &&
                    TryFitRectangle(sampled, out Geometry fittedRectangle))
                { shape = PenShape.Rectangle; return fittedRectangle; }
                // Les autres formes conservent leurs critères de fermeture.
                if (bounds.Width >= 12 && bounds.Height >= 12 && chord <= diagonal * 0.2)
                {
                    var loop = new List<Point>(sampled);
                    loop.Add(loop[0]);
                    var polygon = SimplifyClosed(loop, diagonal * 0.035);
                    if (polygon.Count == 4 && TryRectangle(sampled, polygon, diagonal, out Geometry rectangle))
                    { shape = PenShape.Rectangle; return rectangle; }
                    if (polygon.Count == 3 && PolygonFits(sampled, polygon, diagonal * 0.035) &&
                        Math.Abs(Area(polygon)) > bounds.Width * bounds.Height * 0.22)
                    { shape = PenShape.Triangle; return Polygon(polygon); }
                    if (TryEllipse(sampled, length, out Geometry ellipse))
                    { shape = PenShape.Ellipse; return ellipse; }
                }
            }
            return Smooth(points);
        }

        static bool TryFitRectangle(List<Point> points, out Geometry geometry)
        {
            geometry = null;
            double bestScore = double.MaxValue;
            Rect bestBox = Rect.Empty;
            double bestAngle = 0;
            bool ellipseLike = TryEllipse(points, Length(points), out _);
            // Les axes d'un carré ne sont pas déductibles de sa covariance : on ajuste
            // directement un cadre orienté, puis on vérifie ses côtés et ses quatre coins.
            for (int degrees = 0; degrees < 90; degrees += 2)
            {
                double angle = degrees * Math.PI / 180;
                Vector axis = new Vector(Math.Cos(angle), Math.Sin(angle));
                Vector normal = new Vector(-axis.Y, axis.X);
                var local = points.Select(p => Project(p, axis, normal)).ToList();
                var xs = local.Select(p => p.X).OrderBy(v => v).ToArray();
                var ys = local.Select(p => p.Y).OrderBy(v => v).ToArray();
                // Ignore les petits dépassements isolés à l'approche d'un coin.
                int standardTrim = Math.Max(1, points.Count / 40);
                // Un côté bombé agrandit artificiellement le cadre. Un second ajustement
                // ignore cette bosse et laisse les trois autres côtés définir le cadre.
                foreach (int trim in ellipseLike ? new[] { standardTrim } :
                    new[] { standardTrim, points.Count * 18 / 100 })
                {
                    Rect box = new Rect(new Point(xs[trim], ys[trim]),
                        new Point(xs[xs.Length - trim - 1], ys[ys.Length - trim - 1]));
                    if (box.Width < 12 || box.Height < 12 ||
                        Math.Min(box.Width, box.Height) / Math.Max(box.Width, box.Height) < 0.16) continue;
                    double cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
                    var sides = new int[4];
                    var sideErrors = new double[4];
                    var corners = new bool[4];
                    double sum = 0, worst = 0, turn = 0, travel = 0, previous = 0;
                    for (int i = 0; i < local.Count; i++)
                    {
                        double x = (local[i].X - cx) * 2 / box.Width;
                        double y = (local[i].Y - cy) * 2 / box.Height;
                        double error = Math.Abs(Math.Max(Math.Abs(x), Math.Abs(y)) - 1);
                        sum += error; worst = Math.Max(worst, error);
                        int side = Math.Abs(x) > Math.Abs(y) ? (x < 0 ? 0 : 1) : (y < 0 ? 2 : 3);
                        sides[side]++;
                        sideErrors[side] += error;
                        if (Math.Abs(x) > 0.62 && Math.Abs(y) > 0.62 && Math.Abs(x) + Math.Abs(y) > 1.65)
                            corners[(x < 0 ? 0 : 1) + (y < 0 ? 0 : 2)] = true;
                        double current = Math.Atan2(y, x);
                        if (i > 0)
                        {
                            double delta = current - previous;
                            while (delta > Math.PI) delta -= 2 * Math.PI;
                            while (delta < -Math.PI) delta += 2 * Math.PI;
                            turn += delta; travel += Math.Abs(delta);
                        }
                        previous = current;
                    }
                    double errorMean = sum / local.Count;
                    var sideMeans = Enumerable.Range(0, 4)
                        .Select(i => sides[i] == 0 ? 1 : sideErrors[i] / sides[i]).OrderBy(e => e).ToArray();
                    int cornerCount = corners.Count(c => c);
                    // Une seule arête peut être bombée ou rentrée. Les trois autres côtés et
                    // au moins trois coins doivent alors confirmer l'intention rectangulaire.
                    // On juge les côtés séparément pour ne pas pénaliser tout le geste à cause
                    // du premier mouvement en arc de cercle.
                    bool regularFrame = trim == standardTrim && cornerCount == 4 && errorMean <= 0.115 && worst <= 0.38;
                    bool bowedFrame = !ellipseLike && cornerCount >= 3 && sideMeans[2] <= 0.13 &&
                        sideMeans[3] <= 0.38 && errorMean <= 0.17 && worst <= 0.65;
                    // Un cercle touche les quatre côtés, mais ne s'approche pas des quatre coins.
                    if ((!regularFrame && !bowedFrame) ||
                        sides.Any(n => n < points.Count * 0.1) || Math.Abs(turn) < 5.0 ||
                        Math.Abs(turn) > 7.1 || travel > 8.2) continue;
                    double perimeter = 2 * (box.Width + box.Height);
                    double ratio = (Length(points) + (points[0] - points[points.Count - 1]).Length) / perimeter;
                    if (ratio < 0.8 || ratio > 1.35) continue;
                    if (errorMean < bestScore) { bestScore = errorMean; bestBox = box; bestAngle = angle; }
                }
            }
            if (bestBox.IsEmpty) return false;
            double w = bestBox.Width, h = bestBox.Height;
            Point center = new Point(bestBox.X + w / 2, bestBox.Y + h / 2);
            // Une différence modérée de longueur est normale dans un carré à main levée.
            if (Math.Abs(w - h) / Math.Max(w, h) < 0.24) w = h = (w + h) / 2;
            Vector bestAxis = new Vector(Math.Cos(bestAngle), Math.Sin(bestAngle));
            Vector bestNormal = new Vector(-bestAxis.Y, bestAxis.X);
            geometry = UprightRectangle(center, w, h, bestAxis, bestNormal);
            return true;
        }

        static bool TryRectangle(List<Point> points, List<Point> corners, double size, out Geometry geometry)
        {
            geometry = null;
            for (int i = 0; i < 4; i++)
            {
                Vector a = corners[(i + 1) % 4] - corners[i];
                Vector b = corners[(i + 2) % 4] - corners[(i + 1) % 4];
                if (a.Length < size * 0.12 || b.Length < size * 0.12) return false;
                a.Normalize(); b.Normalize();
                if (Math.Abs(Vector.Multiply(a, b)) > 0.3) return false;
            }
            if (!PolygonFits(points, corners, size * 0.04)) return false;
            Vector axis = (corners[1] - corners[0]) + (corners[2] - corners[3]);
            axis.Normalize();
            Vector normal = new Vector(-axis.Y, axis.X);
            var projected = points.Select(p => Project(p, axis, normal)).ToList();
            Rect box = Bounds(projected);
            Point center = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
            double w = box.Width, h = box.Height;
            if (Math.Abs(w - h) / Math.Max(w, h) < 0.14) w = h = (w + h) / 2;
            geometry = UprightRectangle(center, w, h, axis, normal);
            return true;
        }

        static Geometry UprightRectangle(Point localCenter, double width, double height, Vector axis, Vector normal)
        {
            Point center = Unproject(localCenter, axis, normal);
            // Redresse autour du centre, en conservant les dimensions ajustées ; une boîte
            // englobante du tracé incliné gonflerait artificiellement le carré.
            if (Math.Abs(axis.Y) > Math.Abs(axis.X)) (width, height) = (height, width);
            var geometry = new RectangleGeometry(new Rect(center.X - width / 2, center.Y - height / 2, width, height));
            geometry.Freeze();
            return geometry;
        }

        static bool TryEllipse(List<Point> points, double length, out Geometry geometry)
        {
            geometry = null;
            double mx = points.Average(p => p.X), my = points.Average(p => p.Y);
            double xx = 0, yy = 0, xy = 0;
            foreach (Point p in points) { double x = p.X - mx, y = p.Y - my; xx += x*x; yy += y*y; xy += x*y; }
            double angle = 0.5 * Math.Atan2(2 * xy, xx - yy);
            Vector axis = new Vector(Math.Cos(angle), Math.Sin(angle)), normal = new Vector(-axis.Y, axis.X);
            var local = points.Select(p => Project(p, axis, normal)).ToList();
            Rect box = Bounds(local);
            double rx = box.Width/2, ry = box.Height/2;
            if (Math.Min(rx,ry) < 6 || Math.Max(rx,ry)/Math.Min(rx,ry) > 5) return false;
            Point center = new Point(box.X+rx,box.Y+ry);
            double sum = 0, max = 0, travel = 0, turn = 0;
            double previous = Math.Atan2((local[0].Y-center.Y)/ry,(local[0].X-center.X)/rx);
            foreach (Point p in local)
            {
                double x = (p.X-center.X)/rx, y = (p.Y-center.Y)/ry;
                double error = Math.Abs(Math.Sqrt(x*x+y*y)-1);
                sum += error*error; max = Math.Max(max,error);
                double current = Math.Atan2(y,x), delta = current-previous;
                while(delta > Math.PI) delta -= 2*Math.PI;
                while(delta < -Math.PI) delta += 2*Math.PI;
                turn += delta; travel += Math.Abs(delta); previous = current;
            }
            double perimeter = Math.PI * (3*(rx+ry)-Math.Sqrt((3*rx+ry)*(rx+3*ry)));
            if (Math.Sqrt(sum/local.Count) > 0.085 || max > 0.22 ||
                Math.Abs(turn) < 5.25 || Math.Abs(turn) > 6.9 || travel > 7.5 ||
                length/perimeter < 0.8 || length/perimeter > 1.22) return false;
            if (Math.Abs(rx-ry)/Math.Max(rx,ry) < 0.12) rx = ry = (rx+ry)/2;
            Point worldCenter = Unproject(center,axis,normal);
            var ellipse = new EllipseGeometry(worldCenter,rx,ry);
            ellipse.Transform = new RotateTransform(angle*180/Math.PI,worldCenter.X,worldCenter.Y);
            geometry = ellipse;
            return true;
        }

        static List<Point> SimplifyClosed(List<Point> loop, double tolerance)
        {
            int split = 1;
            for(int i=2;i<loop.Count-1;i++) if((loop[i]-loop[0]).LengthSquared > (loop[split]-loop[0]).LengthSquared) split=i;
            var first = Simplify(loop.GetRange(0,split+1),tolerance);
            var second = Simplify(loop.GetRange(split,loop.Count-split),tolerance);
            first.RemoveAt(first.Count-1); second.RemoveAt(second.Count-1); first.AddRange(second);
            bool changed = true;
            while(changed && first.Count > 3)
            {
                changed=false;
                for(int i=0;i<first.Count;i++)
                    if(Distance(first[i],first[(i+first.Count-1)%first.Count],first[(i+1)%first.Count]) < tolerance)
                    { first.RemoveAt(i); changed=true; break; }
            }
            return first;
        }
        static List<Point> Simplify(List<Point> points,double tolerance)
        {
            double max=0; int index=0;
            for(int i=1;i<points.Count-1;i++)
            { double d=Distance(points[i],points[0],points[points.Count-1]); if(d>max) {max=d;index=i;} }
            if(max <= tolerance) return new List<Point>{points[0],points[points.Count-1]};
            var left=Simplify(points.GetRange(0,index+1),tolerance);
            var right=Simplify(points.GetRange(index,points.Count-index),tolerance);
            left.RemoveAt(left.Count-1);left.AddRange(right);return left;
        }
        static bool PolygonFits(List<Point> points,List<Point> polygon,double tolerance)
        {
            var errors=points.Select(p=>Enumerable.Range(0,polygon.Count).Min(i=>Distance(p,polygon[i],polygon[(i+1)%polygon.Count]))).ToArray();
            double perimeter=0; for(int i=0;i<polygon.Count;i++) perimeter+=(polygon[(i+1)%polygon.Count]-polygon[i]).Length;
            double ratio=(Length(points)+(points[0]-points[points.Count-1]).Length)/perimeter;
            return errors.Average()<tolerance*0.6 && errors.Max()<tolerance*2 && ratio>0.85 && ratio<1.2;
        }
        static double Area(List<Point> p)
        { double area=0;for(int i=0;i<p.Count;i++) area+=p[i].X*p[(i+1)%p.Count].Y-p[i].Y*p[(i+1)%p.Count].X;return area/2; }
        static Point Project(Point p,Vector x,Vector y) => new Point(p.X*x.X+p.Y*x.Y,p.X*y.X+p.Y*y.Y);
        static Point Unproject(Point p,Vector x,Vector y) => new Point(p.X*x.X+p.Y*y.X,p.X*x.Y+p.Y*y.Y);
        static Rect Bounds(List<Point> p) => new Rect(new Point(p.Min(v=>v.X),p.Min(v=>v.Y)),new Point(p.Max(v=>v.X),p.Max(v=>v.Y)));
        static double Length(IReadOnlyList<Point> p) { double total=0;for(int i=1;i<p.Count;i++)total+=(p[i]-p[i-1]).Length;return total; }
        static double Distance(Point p,Point a,Point b)
        { Vector ab=b-a;double t=ab.LengthSquared==0?0:Math.Clamp(Vector.Multiply(p-a,ab)/ab.LengthSquared,0,1);return (p-(a+t*ab)).Length; }
        static List<Point> Resample(List<Point> points,int count)
        {
            double step=Length(points)/(count-1), traversed=0, next=step;
            var result=new List<Point>{points[0]};
            for(int i=1;i<points.Count;i++)
            {
                double length=(points[i]-points[i-1]).Length;
                while(next <= traversed+length && result.Count<count-1)
                {result.Add(points[i-1]+((next-traversed)/length)*(points[i]-points[i-1]));next+=step;}
                traversed+=length;
            }
            result.Add(points[points.Count-1]);return result;
        }
        static Geometry Polygon(IReadOnlyList<Point> points)
        {
            var geometry=new StreamGeometry();using(var ctx=geometry.Open())
            {ctx.BeginFigure(points[0],false,true);for(int i=1;i<points.Count;i++)ctx.LineTo(points[i],true,false);}
            geometry.Freeze();return geometry;
        }
        static Geometry Smooth(List<Point> points)
        {
            var geometry=new StreamGeometry();using(var ctx=geometry.Open())
            {
                ctx.BeginFigure(points[0],false,false);
                for(int i=1;i<points.Count-1;i++)ctx.QuadraticBezierTo(points[i],points[i]+0.5*(points[i+1]-points[i]),true,false);
                ctx.LineTo(points[points.Count-1],true,false);
            }
            geometry.Freeze();return geometry;
        }
    }
}
