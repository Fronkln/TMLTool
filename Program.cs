using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TMLTool
{
    internal class Program
    {
        static int Main(string[] args)
        {
            if (args.Length > 0 && !Directory.Exists(args[0]) && Path.GetExtension(args[0]).Equals(".mtl", StringComparison.OrdinalIgnoreCase))
            {
                return RunMTLExport(args);
            }

            GSTLExtractOptions options;

            try
            {
                if (args.Length > 0 && Directory.Exists(args[0]))
                {
                    args = ResolveDDSFolder(args);
                }

                options = ParseOptions(args);
            }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine(error.Message);
                PrintHelp();

                return 2;
            }

            int status = 0;

            foreach (string input in options.Inputs)
            {
                if (options.Inputs.Count > 1)
                {
                    Console.WriteLine(input);
                }

                if (!ProcessInput(input, options))
                {
                    status = 1;
                }
            }

            return status;
        }

        private static string[] ResolveDDSFolder(string[] args)
        {
            string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[0]));
            string parent = Path.GetDirectoryName(folder);
            string name = Path.GetFileName(folder);

            if (!Directory.EnumerateFiles(folder).Any(path => Path.GetExtension(path).Equals(".dds", StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException($"No DDS files found in {folder}.");
            }

            if (parent is null)
            {
                throw new ArgumentException("Specify a DDS folder with a name.");
            }

            string output = Path.Combine(parent, name + ".txl");

            if (args.Length > 1 && Path.GetExtension(args[1]).Equals(".txl", StringComparison.OrdinalIgnoreCase))
            {
                return [$"--repack={folder}", $"--output-file={output}", .. args[2..], "--", args[1]];
            }

            string input = null;
            string extractionSuffix = "_textures";

            if (name.EndsWith(extractionSuffix, StringComparison.OrdinalIgnoreCase))
            {
                string original = Path.Combine(parent, name[..^extractionSuffix.Length] + ".txl");

                if (File.Exists(original))
                {
                    input = original;
                }
            }

            if (input is null)
            {
                string[] candidates = Directory.EnumerateFiles(parent).Where(path => Path.GetExtension(path).Equals(".txl", StringComparison.OrdinalIgnoreCase) && !string.Equals(path, output, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();

                if (candidates.Length != 1)
                {
                    throw new ArgumentException("Could not identify one original TXL. Specify its path after the DDS folder.");
                }

                input = candidates[0];
            }

            return [$"--repack={folder}", $"--output-file={output}", .. args[1..], "--", input];
        }

        private static int RunMTLExport(string[] args)
        {
            if (args.Length > 1 && (args[1] == "--repack" || args[1].StartsWith("--repack=", StringComparison.Ordinal)))
            {
                Console.Error.WriteLine("MTL repacking from GMT files is not supported yet.");

                return 2;
            }

            if (args.All(path => Path.GetExtension(path).Equals(".mtl", StringComparison.OrdinalIgnoreCase) && (args.Length == 1 || File.Exists(path))))
            {
                return ExportDroppedMTLFiles(args);
            }

            if (args.Length is < 2 or > 3 || args[1].StartsWith("--", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("Usage: TMLTool INPUT.mtl OUTPUT_DIRECTORY [GROUP_NAME_OR_INDEX]");

                return 2;
            }

            try
            {
                MTLExtract.ExportArchive(args[0], args[1], args.Length == 3 ? args[2] : null);

                return 0;
            }
            catch (Exception error) when (IsExportError(error))
            {
                Console.Error.WriteLine($"TMLTool ({args[0]}): {error.Message}");

                return 1;
            }
        }

        private static bool IsExportError(Exception error) => error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or OverflowException;

        private static int ExportDroppedMTLFiles(string[] files)
        {
            int failed = 0;

            foreach (string file in files)
            {
                try
                {
                    string input = Path.GetFullPath(file);
                    string basePath = Path.Combine(Path.GetDirectoryName(input), Path.GetFileNameWithoutExtension(input) + "_gmt");
                    string output = basePath;

                    for (int suffix = 2; Directory.Exists(output) || File.Exists(output); suffix++)
                    {
                        output = $"{basePath}_{suffix}";
                    }

                    Console.WriteLine($"Exporting {Path.GetFileName(input)} to {output}");
                    MTLExtract.ExportArchive(input, output, null, showProgress: true);
                }
                catch (Exception error) when (IsExportError(error))
                {
                    failed++;
                    Console.Error.WriteLine(error.Message);
                }
            }

            if (files.Length > 1)
            {
                Console.WriteLine($"Finished {files.Length - failed} of {files.Length} archives.");
            }

            return failed == 0 ? 0 : 1;
        }

        private static bool ProcessInput(string input, GSTLExtractOptions options)
        {
            try
            {
                using FileStream source = File.OpenRead(input);
                List<GSTLEntry> entries = GSTLExtract.ReadEntries(source);

                if (options.RepackDirectory is not null)
                {
                    long previousEnd = 0;

                    foreach (GSTLEntry entry in entries.OrderBy(e => e.Offset))
                    {
                        if (entry.Offset < previousEnd)
                        {
                            throw new InvalidDataException($"Cannot repack overlapping texture data ({entry.Name}).");
                        }

                        previousEnd = entry.Offset + entry.GSTLGroup.Size;
                    }
                }

                if (options.RepackDirectory is not null)
                {
                    string output = options.Output ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(input)), Path.GetFileNameWithoutExtension(input) + "_repacked.txl");
                    GSTLRepack.Repack(source, entries, options, output);
                }
                else if (entries.Count == 0)
                {
                    Console.WriteLine("The container has no textures.");
                }
                else
                {
                    string directory = options.Output ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(input)), Path.GetFileNameWithoutExtension(input) + "_textures");
                    GSTLExtract.Extract(source, entries, directory, options.Overwrite);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
                Console.Error.WriteLine(error.Message);

                return false;
            }

            return true;
        }

        private static GSTLExtractOptions ParseOptions(string[] args)
        {
            var options = new GSTLExtractOptions();
            bool endOfOptions = false;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];

                if (endOfOptions || !arg.StartsWith('-'))
                {
                    options.Inputs.Add(arg);
                    continue;
                }

                string[] parts = arg.Split('=', 2);
                switch (parts[0])
                {
                    case "--repack":
                        options.RepackDirectory = OptionValue(args, parts, ref i);
                        break;
                    case "-o":
                    case "--output-dir":
                    case "--output-file":
                        options.Output = OptionValue(args, parts, ref i);
                        break;
                    case "--" when parts.Length == 1:
                        endOfOptions = true;
                        break;
                    case "--overwrite" when parts.Length == 1:
                        options.Overwrite = true;
                        break;
                    default:
                        throw new ArgumentException($"Unrecognized option {arg}.");
                }
            }

            if (options.Inputs.Count == 0)
            {
                throw new ArgumentException("Give a input TXL or MTL file.");
            }

            if (options.RepackDirectory is not null && options.Inputs.Count != 1)
            {
                throw new ArgumentException("--repack requires a single input file.");
            }

            if (options.Inputs.Count > 1 && options.Output is not null)
            {
                throw new ArgumentException("--output-dir requires a single input file.");
            }

            return options;
        }

        private static string OptionValue(string[] args, string[] parts, ref int index)
        {
            if (parts.Length == 2 && parts[1].Length > 0)
            {
                return parts[1];
            }

            if (parts.Length == 1 && index + 1 < args.Length && !args[index + 1].StartsWith('-'))
            {
                return args[++index];
            }

            throw new ArgumentException($"{parts[0]} requires a value.");
        }

        private static void PrintHelp()
        {
            Console.WriteLine("Usage:");
            Console.WriteLine("TMLTool INPUT.txl [INPUT.txl ...] [-o DIRECTORY] [--overwrite]");
            Console.WriteLine("TMLTool INPUT.txl --repack DIRECTORY [-o OUTPUT.txl] [--overwrite]");
            Console.WriteLine("TMLTool DDS_FOLDER [INPUT.txl] [--overwrite]");
            Console.WriteLine("  Folder mode writes <folder_name>.txl beside the DDS folder.");
            Console.WriteLine("TMLTool INPUT.mtl OUTPUT_DIRECTORY [GROUP_NAME_OR_INDEX]");
            Console.WriteLine("TMLTool INPUT.mtl [INPUT.mtl ...]");
            Console.WriteLine();
            Console.WriteLine();
            Console.WriteLine("  -o, --output-dir DIR    Extraction destination.");
            Console.WriteLine("                          Default: <input file>_textures beside the input.");
            Console.WriteLine("  -o, --output-file FILE Repacked TXL destination.");
            Console.WriteLine("                          Default: <input file>_repacked.txl beside the input.");
            Console.WriteLine("  --repack DIRECTORY      Read replacement textures from DIRECTORY.");
            Console.WriteLine("  --overwrite             Replace existing output files.");
        }
    }
}
