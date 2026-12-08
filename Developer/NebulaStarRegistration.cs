using System.Numerics;

namespace Omni.Developer;

internal static partial class NebulaStars
{
    private sealed record Transform(Complex Scale, Complex Shift, Complex[]? Polynomial = null)
    {
        internal Complex Apply(Complex point)
        {
            if (Polynomial == null) return Scale * point + Shift;
            double[] terms = Terms(point);
            Complex result = Complex.Zero;
            for (int column = 0; column < terms.Length; column++) result += terms[column] * Polynomial[column];
            return result;
        }
    }

    private readonly record struct Pair(Complex Catalog, Complex Image);
    private sealed class Grid
    {
        private const double Size = 8;
        private readonly Dictionary<(int X, int Y), List<int>> cells = [];

        internal Grid(Complex[] points)
        {
            for (int i = 0; i < points.Length; i++)
            {
                var cell = Cell(points[i]);
                if (!cells.TryGetValue(cell, out var indices)) cells.Add(cell, indices = []);
                indices.Add(i);
            }
        }

        internal IEnumerable<int> Near(Complex point, double radius)
        {
            int range = (int)Math.Floor(radius / Size) + 1;
            var (x, y) = Cell(point);
            for (int i = x - range; i <= x + range; i++)
                for (int j = y - range; j <= y + range; j++)
                    if (cells.TryGetValue((i, j), out var indices))
                        foreach (int index in indices) yield return index;
        }

        private static (int X, int Y) Cell(Complex point) =>
            ((int)Math.Floor(point.Real / Size), (int)Math.Floor(point.Imaginary / Size));
    }

    private static (Transform Transform, double Sigma, int Pairs) Register(Star[] stars, Gaia[] gaia)
    {
        var brightStars = stars.OrderByDescending(star => star.Flux).Take(200).Select(star => star.Position).ToArray();
        var brightGaia = gaia.OrderBy(star => star.Magnitude).Take(400).Select(star => star.Position).ToArray();
        if (brightStars.Length == 0 || brightGaia.Length == 0) return (new Transform(Complex.One, Complex.Zero), double.NaN, 0);
        Complex rough = Peak(brightStars, brightGaia, new Complex(-640, -640), 8, 160, true);
        Complex fine = Peak(brightStars, brightGaia, rough - new Complex(16, 16), 2, 16, false);
        var transform = new Transform(Complex.One, fine);
        double radius = 6, sigma = double.NaN;
        List<Pair> pairs = [];
        var grid = new Grid(brightStars);
        for (int step = 0; step < 10; step++)
        {
            pairs = [];
            foreach (Complex gaiaPosition in brightGaia)
            {
                Complex predicted = transform.Apply(gaiaPosition);
                int closest = -1;
                double closestDistance = radius;
                foreach (int index in grid.Near(predicted, radius))
                {
                    double distance = Complex.Abs(brightStars[index] - predicted);
                    if (distance >= closestDistance) continue;
                    closest = index; closestDistance = distance;
                }
                if (closest >= 0) pairs.Add(new Pair(gaiaPosition, brightStars[closest]));
            }
            if (pairs.Count < 2) break;
            for (int fit = 0; fit < 2; fit++)
            {
                if (step >= 4 && pairs.Count >= 40 && FitPolynomial(pairs) is { } coefficients)
                    transform = transform with { Polynomial = coefficients };
                else if (pairs.Count >= 8) transform = FitSimilarity(pairs);
                else
                {
                    var shifts = pairs.Select(pair => pair.Image - pair.Catalog).ToArray();
                    transform = new Transform(Complex.One, new Complex(Median(shifts.Select(shift => shift.Real)),
                        Median(shifts.Select(shift => shift.Imaginary))));
                }
                double[] errors = pairs.Select(pair => Complex.Abs(transform.Apply(pair.Catalog) - pair.Image)).ToArray();
                sigma = Median(errors) / 1.1774;
                var kept = pairs.Where((_, index) => errors[index] <= Math.Max(3 * sigma, 1)).ToList();
                if (kept.Count < 2 || kept.Count == pairs.Count) break;
                pairs = kept;
            }
            radius = Math.Min(6, Math.Max(3, 3 * sigma));
        }
        return (transform, sigma, pairs.Count);
    }

    private static Complex Peak(Complex[] stars, Complex[] gaia, Complex minimum, int step, int bins, bool preferCenter)
    {
        var votes = new double[bins, bins];
        for (int i = 0; i < stars.Length; i++)
            for (int j = 0; j < gaia.Length; j++)
            {
                Complex difference = (stars[i] - gaia[j] - minimum) / step;
                if (difference.Real < 0 || difference.Imaginary < 0 || difference.Real > bins || difference.Imaginary > bins) continue;
                int x = Math.Min((int)difference.Real, bins - 1), y = Math.Min((int)difference.Imaginary, bins - 1);
                votes[x, y] += 1 / Math.Sqrt((i + 1) * (j + 1));
            }
        Complex winner = default;
        double best = double.NegativeInfinity;
        for (int x = 0; x < bins; x++)
            for (int y = 0; y < bins; y++)
            {
                Complex center = minimum + new Complex((x + .5) * step, (y + .5) * step);
                double score = votes[x, y] - (preferCenter ? .0001 * Complex.Abs(center) : 0);
                if (score <= best) continue;
                winner = center; best = score;
            }
        return winner;
    }

    private static Transform FitSimilarity(List<Pair> pairs)
    {
        Complex centerCatalog = pairs.Aggregate(Complex.Zero, (sum, pair) => sum + pair.Catalog) / pairs.Count;
        Complex centerImage = pairs.Aggregate(Complex.Zero, (sum, pair) => sum + pair.Image) / pairs.Count;
        double denominator = 0;
        Complex numerator = Complex.Zero;
        foreach (Pair pair in pairs)
        {
            Complex centered = pair.Catalog - centerCatalog;
            numerator += (pair.Image - centerImage) * Complex.Conjugate(centered);
            denominator += centered.Real * centered.Real + centered.Imaginary * centered.Imaginary;
        }
        Complex scale = denominator > 0 ? numerator / denominator : Complex.One;
        return new Transform(scale, centerImage - scale * centerCatalog);
    }

    private static double[] Terms(Complex point)
    {
        double x = point.Real / 1000, y = point.Imaginary / 1000;
        return [1, x, y, x * x, x * y, y * y];
    }

    private static Complex[]? FitPolynomial(List<Pair> pairs)
    {
        // Householder QR solves the two pixel coordinates without forming the normal equations.
        double[][] matrix = pairs.Select(pair => Terms(pair.Catalog)).ToArray();
        Complex[] rhs = pairs.Select(pair => pair.Image).ToArray();
        int columns = matrix[0].Length;
        for (int column = 0; column < columns; column++)
        {
            var reflection = new double[matrix.Length - column];
            double squared = 0;
            for (int row = column; row < matrix.Length; row++)
            {
                double value = matrix[row][column];
                reflection[row - column] = value;
                squared += value * value;
            }
            if (squared < 1e-24) return null;
            reflection[0] += Math.CopySign(Math.Sqrt(squared), reflection[0]);
            double multiplier = 2 / reflection.Sum(value => value * value);
            for (int target = column; target < columns; target++)
            {
                double dot = 0;
                for (int i = 0; i < reflection.Length; i++) dot += reflection[i] * matrix[column + i][target];
                for (int i = 0; i < reflection.Length; i++) matrix[column + i][target] -= multiplier * dot * reflection[i];
            }
            Complex right = Complex.Zero;
            for (int i = 0; i < reflection.Length; i++) right += reflection[i] * rhs[column + i];
            for (int i = 0; i < reflection.Length; i++) rhs[column + i] -= multiplier * reflection[i] * right;
        }
        var result = new Complex[columns];
        for (int column = columns - 1; column >= 0; column--)
        {
            Complex value = rhs[column];
            for (int j = column + 1; j < columns; j++) value -= matrix[column][j] * result[j];
            result[column] = value / matrix[column][column];
        }
        return result;
    }

    private static int[] Match(Star[] stars, Gaia[] gaia, Complex[] placed, double radius, double? zero)
    {
        var grid = new Grid(placed);
        return stars.Select(star =>
        {
            double? predicted = zero - 2.5 * Math.Log10(Math.Max(star.Flux, 1e-30));
            return Closest(star.Position, placed, grid, radius, index =>
            {
                double? difference = gaia[index].Magnitude - predicted;
                return difference == null || (difference <= 1.5 && (star.Saturated || difference >= -1.5));
            });
        }).ToArray();
    }

    private static (double? Zero, double? Spread) MagnitudeZero(Star[] stars, Gaia[] gaia, Complex[] placed, double radius)
    {
        var grid = new Grid(placed);
        var differences = new List<double>();
        foreach (Star star in stars)
        {
            if (star.Saturated || star.Flux <= 0) continue;
            int closest = Closest(star.Position, placed, grid, radius);
            if (closest >= 0) differences.Add(gaia[closest].Magnitude + 2.5 * Math.Log10(star.Flux));
        }
        if (differences.Count < 5) return (null, null);
        double zero = Median(differences);
        return (zero, 1.4826 * Median(differences.Select(value => Math.Abs(value - zero))));
    }

    private static int Closest(Complex point, Complex[] placed, Grid grid, double radius, Func<int, bool>? eligible = null)
    {
        double closestDistance = radius;
        int closest = -1;
        foreach (int index in grid.Near(point, radius))
        {
            double distance = Complex.Abs(placed[index] - point);
            if (distance > closestDistance || (eligible != null && !eligible(index))) continue;
            closest = index; closestDistance = distance;
        }
        return closest;
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.Order().ToArray();
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2 : sorted[middle];
    }
}
