namespace Lib;

public interface ICalculator { int Add(int a, int b); }

public class Calculator : ICalculator
{
    public int Add(int a, int b) => Helper.Normalize(a) + Helper.Normalize(b);
    public int Twice(int a) => Add(a, a);
}

public static class Helper
{
    public static int Normalize(int v) => v < 0 ? 0 : v;
}

public class ScientificCalculator : Calculator
{
    public double Sqrt(int a) => System.Math.Sqrt(Twice(a));
}
