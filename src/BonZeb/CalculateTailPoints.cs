using System;
using System.ComponentModel;
using System.Linq;
using System.Reactive.Linq;
using OpenCV.Net;
using Bonsai;

namespace BonZeb
{

    [Description("Calculates the tail points using the tail calculation method. Distances are measured in number of pixels in the image and tail points are calculated at subpixel resolution.")]
    [WorkflowElementCategory(ElementCategory.Transform)]

    public class CalculateTailPoints : Transform<CentroidData, TailPointData>
    {

        private const double NoHeadingDirection = -1;

        public CalculateTailPoints()
        {
            PixelSearchMethod = PixelSearchMethod.Brightest;
            DistTailBase = 12;
            HeadingDirection = NoHeadingDirection;
            NumTailSegments = 7;
            DistTailPoints = 6;
            RangeTailPointAngles = 120;
            OffsetX = 0;
            OffsetY = 0;
            TailPointCalculationMethod = TailPointCalculationMethod.PixelSearch;
        }

        private int distTailBase;
        private SearchArc tailBaseArc;
        [Description("Distance between the eyes and the tail trunk in number of pixels. Only used for the EyeTracking method and Centroid method.")]
        public int DistTailBase { get => distTailBase; set { distTailBase = value > 0 ? value : 0; tailBaseArc = new SearchArc(distTailBase, 360); } }

        private double headingDirection;
        [Description("Angle of heading direction in degrees. If value is -1, no heading direction will be used. Otherwise, the heading direction supplied will seed the tail tracking search algorithm.")]
        public double HeadingDirection { get => headingDirection; set => headingDirection = value < 0 ? NoHeadingDirection : value > 360 ? 360 : value; }

        private int numTailSegments;
        [Description("Number of tail segments to calculate.")]
        public int NumTailSegments { get => numTailSegments; set => numTailSegments = value > 0 ? value : 0; }

        private int distTailPoints;
        private SearchArc tailPointArc;
        [Description("Distance between tail points in number of pixels. Value must be greater than or equal to 5.")]
        public int DistTailPoints { get => distTailPoints; set { distTailPoints = value > 5 ? value : 5; tailPointArc = new SearchArc(distTailPoints, rangeTailPointAngles); } }

        private double rangeTailPointAngles;
        [Description("Range of angles in degrees for searching for points along the arc of the previous point and radius of the distance between tail points. The arc is centered on the direction of the previous tail segment.")]
        public double RangeTailPointAngles { get => rangeTailPointAngles; set { rangeTailPointAngles = value < 0 ? 0 : value > 360 ? 360 : value; tailPointArc = new SearchArc(distTailPoints, rangeTailPointAngles); } }

        [Description("Method to use when searching for comparing pixel values. Darkest searches for darkest pixels in image whereas brightest searches for brightest pixels.")]
        public PixelSearchMethod PixelSearchMethod { get; set; }

        [Description("Offset to apply to X values of tail points.")]
        public int OffsetX { get; set; }

        [Description("Offset to apply to Y values of tail points.")]
        public int OffsetY { get; set; }

        private int? tailTipContrastThreshold;
        [Description("Optional threshold to stop the tail point calculation method when the contrast detected is too low.")]
        public int? TailTipContrastThreshold { get => tailTipContrastThreshold; set => tailTipContrastThreshold = value.HasValue ? value : null; }

        [Description("The method used for calculating tail points.")]
        public TailPointCalculationMethod TailPointCalculationMethod { get; set; }

        public override IObservable<TailPointData> Process(IObservable<CentroidData> source)
        {
            return source.Select(value => GetTailPoints(value));
        }

        public IObservable<TailPointData> Process(IObservable<Tuple<Point2f, IplImage>> source)
        {
            return source.Select(value => GetTailPoints(value.Item1, value.Item2));
        }

        public IObservable<TailPointData> Process(IObservable<Tuple<IplImage, Point2f>> source)
        {
            return source.Select(value => GetTailPoints(value.Item2, value.Item1));
        }

        public IObservable<TailPointData> Process(IObservable<Tuple<Point2f, RawImageData>> source)
        {
            return source.Select(value => GetTailPoints(value.Item1, value.Item2));
        }

        public IObservable<TailPointData> Process(IObservable<Tuple<RawImageData, Point2f>> source)
        {
            return source.Select(value => GetTailPoints(value.Item2, value.Item1));
        }

        public IObservable<TailPointData[]> Process(IObservable<MultiAnimalTrackingData> source)
        {
            return source.Select(value => GetTailPoints(value));
        }

        public IObservable<TailPointData[]> Process(IObservable<Tuple<MultiAnimalTrackingData, IplImage>> source)
        {
            return source.Select(value => GetTailPoints(value.Item1.OrderedCentroids, value.Item2, value.Item2));
        }

        public IObservable<TailPointData[]> Process(IObservable<Tuple<IplImage, MultiAnimalTrackingData>> source)
        {
            return source.Select(value => GetTailPoints(value.Item2.OrderedCentroids, value.Item1, value.Item1));
        }

        public TailPointData GetTailPoints(CentroidData data)
        {
            Point2f[] points = CalculateTailPointsFunc(data.Centroid, ConvertToRawImageData(data.BackgroundSubtractedImage ?? data.Image));
            return new TailPointData(points, data.Image);
        }

        public TailPointData[] GetTailPoints(MultiAnimalTrackingData data)
        {
            if (data.Image == null)
            {
                throw new InvalidOperationException("The multi-animal tracking data does not contain an image.");
            }
            return GetTailPoints(data.OrderedCentroids, data.BackgroundSubtractedImage ?? data.Image, data.Image);
        }

        private TailPointData[] GetTailPoints(Point2f[] centroids, IplImage searchImage, IplImage outputImage)
        {
            // Calculates the tail points of each centroid in the search image. The output follows the order of the centroids.
            centroids = centroids ?? new Point2f[0];
            RawImageData image = ConvertToRawImageData(searchImage);
            TailPointData[] tailPoints = new TailPointData[centroids.Length];
            for (int i = 0; i < centroids.Length; i++)
            {
                tailPoints[i] = new TailPointData(CalculateTailPointsFunc(centroids[i], image), outputImage);
            }
            return tailPoints;
        }

        public TailPointData GetTailPoints(Point2f centroid, IplImage image)
        {
            Point2f[] points = CalculateTailPointsFunc(centroid, ConvertToRawImageData(image));
            return new TailPointData(points, image);
        }

        public TailPointData GetTailPoints(Point2f centroid, RawImageData image)
        {
            Point2f[] points = CalculateTailPointsFunc(centroid, image);
            return new TailPointData(points, null);
        }

        private static RawImageData ConvertToRawImageData(IplImage image)
        {
            return new RawImageData(Utilities.ConvertIplImageToByteArray(image), image.Width, image.Height, image.WidthStep);
        }

        private Point2f[] CalculateTailPointsFunc(Point2f centroid, RawImageData image)
        {
            /*Function that returns the centroid, the tail base and one point per tail segment.
            Each point is found on an arc centered on the direction of the previous segment, at subpixel resolution.
            The tail is cut short at the first segment where no point is found.*/

            if (float.IsNaN(centroid.X) || float.IsNaN(centroid.Y))
            {
                return new Point2f[] { new Point2f(float.NaN, float.NaN) };
            }
            SearchArc baseArc = tailBaseArc;
            SearchArc pointArc = tailPointArc;
            double[] values = new double[Math.Max(baseArc.Count, pointArc.Count)];
            Point2f[] points = new Point2f[numTailSegments + 2];
            points[0] = centroid;
            points[1] = FindTailBase(baseArc, centroid, image, values);
            for (int i = 1; i < points.Length - 1; i++)
            {
                GetDirection(points[i - 1], points[i], out double directionX, out double directionY);
                if (!FindPointOnArc(pointArc, points[i], directionX, directionY, TailPointCalculationMethod, true, image, values, out points[i + 1]))
                {
                    Array.Resize(ref points, i + 1);
                    break;
                }
            }
            if (OffsetX != 0 || OffsetY != 0)
            {
                points = Utilities.OffsetPoints(points, OffsetX, OffsetY);
            }

            return points;
        }

        private Point2f FindTailBase(SearchArc arc, Point2f centroid, RawImageData image, double[] values)
        {
            // Function that returns the tail base, either at the heading direction from the centroid or at the brightest or darkest position on the circle around the centroid.
            if (headingDirection == NoHeadingDirection)
            {
                FindPointOnArc(arc, centroid, 1, 0, TailPointCalculationMethod.PixelSearch, false, image, values, out Point2f tailBase);
                return tailBase;
            }
            double heading = Utilities.ConvertDegreesToRadians(headingDirection);
            return arc.GetPoint(centroid, 1, 0, heading);
        }

        private static void GetDirection(Point2f from, Point2f to, out double directionX, out double directionY)
        {
            // Function that returns the unit vector pointing from one point to another. Coincident points give the direction of the X axis.
            directionX = (double)to.X - from.X;
            directionY = (double)to.Y - from.Y;
            double length = Math.Sqrt(directionX * directionX + directionY * directionY);
            if (length > 0)
            {
                directionX /= length;
                directionY /= length;
            }
            else
            {
                directionX = 1;
                directionY = 0;
            }
        }

        private bool FindPointOnArc(SearchArc arc, Point2f origin, double directionX, double directionY, TailPointCalculationMethod method, bool applyThreshold, RawImageData image, double[] values, out Point2f point)
        {
            /*Function that finds the point on an arc around an origin that best matches the tail.
            The arc is centered on the given unit direction and sampled with bilinear interpolation of the image.
            The position along the arc is fractional, so the point returned is not limited to pixel positions.
            Returns false when the contrast along the arc is below the tail tip contrast threshold or gives no weight to any sample.*/

            int count = arc.Count;
            double minValue = double.PositiveInfinity, maxValue = double.NegativeInfinity;
            point = new Point2f(float.NaN, float.NaN);

            for (int i = 0; i < count; i++)
            {
                arc.GetOffset(arc.Cos[i], arc.Sin[i], directionX, directionY, out double offsetX, out double offsetY);
                double value = Interpolate(image, origin.X + offsetX, origin.Y + offsetY);
                values[i] = value;
                minValue = Math.Min(value, minValue);
                maxValue = Math.Max(value, maxValue);
            }

            if (applyThreshold && tailTipContrastThreshold.HasValue && maxValue - minValue < tailTipContrastThreshold.Value)
            {
                return false;
            }

            bool brightest = PixelSearchMethod != PixelSearchMethod.Darkest;
            double position;
            if (method == TailPointCalculationMethod.PixelSearch)
            {
                position = FindExtremum(values, count, brightest ? maxValue : minValue, arc.Closed);
            }
            else
            {
                double totalWeight = ConvertToWeights(values, count, brightest ? minValue : maxValue);
                if (totalWeight == 0)
                {
                    return false;
                }
                position = method == TailPointCalculationMethod.CenterOfMass ? FindCenterOfMass(values, count, totalWeight) : FindWeightedMedian(values, count, totalWeight);
            }

            point = arc.GetPoint(origin, directionX, directionY, arc.GetAngle(position));
            return true;
        }

        private static double FindExtremum(double[] values, int count, double extremum, bool closed)
        {
            /*Function that returns the fractional index of the brightest or darkest value along an arc.
            The index is the middle of the first run of samples equal to the extremum.
            A run of a single sample is refined with the vertex of the parabola through the sample and its two neighbors.*/

            int first = Array.IndexOf(values, extremum, 0, count);
            int last = first;
            while (last + 1 < count && values[last + 1] == extremum)
            {
                last++;
            }
            double position = (first + last) / 2.0;
            bool hasNeighbors = count > 2 && (closed || (first > 0 && first < count - 1));
            if (first == last && hasNeighbors)
            {
                double before = values[(first + count - 1) % count];
                double after = values[(first + 1) % count];
                double curvature = before - 2 * extremum + after;
                if (curvature != 0)
                {
                    position += Math.Min(Math.Max(0.5 * (before - after) / curvature, -0.5), 0.5);
                }
            }
            return position;
        }

        private static double ConvertToWeights(double[] values, int count, double baseValue)
        {
            // Function that replaces each value with its absolute difference from the base value and returns the sum of the differences.
            double totalWeight = 0;
            for (int i = 0; i < count; i++)
            {
                values[i] = Math.Abs(values[i] - baseValue);
                totalWeight += values[i];
            }
            return totalWeight;
        }

        private static double FindCenterOfMass(double[] weights, int count, double totalWeight)
        {
            // Function that returns the weighted mean of the indices along an arc.
            double moment = 0;
            for (int i = 0; i < count; i++)
            {
                moment += i * weights[i];
            }
            return moment / totalWeight;
        }

        private static double FindWeightedMedian(double[] weights, int count, double totalWeight)
        {
            // Function that returns the fractional index along an arc at which the cumulative weight reaches half of the total. The weight of each sample is spread evenly over one step of the arc.
            double half = totalWeight / 2;
            double cumulativeWeight = 0;
            double position = count - 1;
            for (int i = 0; i < count; i++)
            {
                if (weights[i] > 0 && cumulativeWeight + weights[i] >= half)
                {
                    position = i + (half - cumulativeWeight) / weights[i] - 0.5;
                    break;
                }
                cumulativeWeight += weights[i];
            }
            return Math.Min(Math.Max(position, 0), count - 1);
        }

        private static double Interpolate(RawImageData image, double x, double y)
        {
            // Function that returns the value of an image at a fractional position using bilinear interpolation. Positions outside the image take the value of the nearest edge.
            byte[] imageData = image.ImageData;
            int lastColumn = image.Width - 1, lastRow = image.Height - 1;
            x = Math.Min(Math.Max(x, 0), lastColumn);
            y = Math.Min(Math.Max(y, 0), lastRow);
            int x0 = (int)x, y0 = (int)y;
            int x1 = Math.Min(x0 + 1, lastColumn), y1 = Math.Min(y0 + 1, lastRow);
            double fractionX = x - x0, fractionY = y - y0;
            int row0 = y0 * image.WidthStep, row1 = y1 * image.WidthStep;
            double upper = (1 - fractionX) * imageData[row0 + x0] + fractionX * imageData[row0 + x1];
            double lower = (1 - fractionX) * imageData[row1 + x0] + fractionX * imageData[row1 + x1];
            return (1 - fractionY) * upper + fractionY * lower;
        }

        private sealed class SearchArc
        {
            /*Class that holds the angles sampled along an arc of a circle, measured from the direction the arc is centered on.
            Samples are evenly spaced, symmetric about that direction and no further apart than the maximum sample spacing.
            A range of 360 degrees gives a closed circle, on which the first and last samples are neighbors.*/

            private const double MaxSampleSpacing = 1;

            public double Radius { get; }
            public double Start { get; }
            public double Step { get; }
            public bool Closed { get; }
            public double[] Cos { get; }
            public double[] Sin { get; }
            public int Count => Cos.Length;

            public SearchArc(double radius, double rangeDegrees)
            {
                double range = Utilities.ConvertDegreesToRadians(rangeDegrees);
                int count = 1;
                Radius = radius;
                if (radius > 0 && rangeDegrees >= 360)
                {
                    count = Math.Max(1, (int)Math.Ceiling(2 * Math.PI * radius / MaxSampleSpacing));
                    Start = -Math.PI;
                    Step = 2 * Math.PI / count;
                    Closed = true;
                }
                else if (radius > 0 && range > 0)
                {
                    count = Math.Max(2, (int)Math.Ceiling(radius * range / MaxSampleSpacing) + 1);
                    Start = -range / 2;
                    Step = range / (count - 1);
                }
                Cos = new double[count];
                Sin = new double[count];
                for (int i = 0; i < count; i++)
                {
                    Cos[i] = Math.Cos(GetAngle(i));
                    Sin[i] = Math.Sin(GetAngle(i));
                }
            }

            public double GetAngle(double position)
            {
                // Function that returns the angle at a fractional sample index.
                return Start + position * Step;
            }

            public void GetOffset(double cos, double sin, double directionX, double directionY, out double offsetX, out double offsetY)
            {
                // Function that returns the offset from the center of the arc to the point at an angle from the given unit direction.
                offsetX = Radius * (directionX * cos - directionY * sin);
                offsetY = Radius * (directionY * cos + directionX * sin);
            }

            public Point2f GetPoint(Point2f origin, double directionX, double directionY, double angle)
            {
                // Function that returns the point on an arc around the origin at an angle from the given unit direction.
                GetOffset(Math.Cos(angle), Math.Sin(angle), directionX, directionY, out double offsetX, out double offsetY);
                return new Point2f((float)(origin.X + offsetX), (float)(origin.Y + offsetY));
            }
        }
    }
}
