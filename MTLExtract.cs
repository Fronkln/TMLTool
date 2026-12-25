using System;
using System.Collections.Generic;
using System.IO;

namespace TMLTool
{
    //Also known as: GMT files without the fuckin header
    internal static class MTLExtract
    {
        internal static void ExportArchive(string input, string destination, string selection, bool showProgress = false)
        {
            using MTLArchive archive = new MTLArchive(input);
            IReadOnlyList<MTLGroup> groups = archive.SelectGroups(selection);
            var targets = new List<(MTLGroup Group, string Path)>();

            string output = Path.GetFullPath(destination);

            foreach (MTLGroup group in groups)
            {
                string groupName = archive.GetName(group.NameIndex);
                string name = groupName + ".gmt";

                if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                {
                    throw new InvalidDataException($"Invalid GMT filename: {name}");
                }

                string path = Path.Combine(output, name);

                if (File.Exists(path) || Directory.Exists(path))
                {
                    throw new InvalidDataException($"Output already exists: {path}");
                }

                targets.Add((group, path));
            }

            Directory.CreateDirectory(output);

            int animationCount = 0;
            int completedGroups = 0;

            foreach (var (group, path) in targets)
            {
                try
                {
                    Console.WriteLine($"Extracting {Path.GetFileName(path)}");
                    GMTWriter.Convert(archive, group, path);
                }
                catch (Exception error) when (error is InvalidDataException or OverflowException or EndOfStreamException)
                {
                    throw new InvalidDataException($"Group {group.Index} ({archive.GetName(group.NameIndex)}): {error.Message}", error);
                }

                animationCount += group.Count;
                completedGroups++;

                if (showProgress && completedGroups % 1000 == 0 && completedGroups < groups.Count)
                {
                    Console.WriteLine($"Exported {completedGroups:N0} of {groups.Count:N0} groups.");
                }
            }

            Console.WriteLine($"Exported {groups.Count:N0} GMT file(s), {animationCount:N0} animation(s).");
        }
    }
}
