using System;
using Omni.Editor.State;

internal static class EmitConstants
{
    private static int Main(string[] args)
    {
        if (args.Length != 2 ||
            !int.TryParse(args[0], out int totalBits) ||
            !int.TryParse(args[1], out int fractionalBits))
        {
            Console.Error.WriteLine("usage: EmitConstants <totalBits> <fractionalBits>");
            return 2;
        }

        Console.Write(LogicalPrecisionCodeGenerator.GenerateMathConstants(
            totalBits,
            fractionalBits));
        return 0;
    }
}