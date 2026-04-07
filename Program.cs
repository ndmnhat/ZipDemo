using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ICSharpCode.SharpZipLib.Zip;

namespace ZipDemo
{
    internal class Program
    {
        private const int DefaultBufferSize = 81920;

        static int Main(string[] args)
        {
            try
            {
                if (args.Length == 0)
                {
                    PrintUsage();
                    return 2;
                }

                string command = args[0].Trim().ToLowerInvariant();
                switch (command)
                {
                    case "zip":
                        return RunZip(args.Skip(1).ToArray());
                    case "unzip":
                        return RunUnzip(args.Skip(1).ToArray());
                    case "-h":
                    case "--help":
                    case "help":
                        PrintUsage();
                        return 0;
                    default:
                        Console.Error.WriteLine("Unknown command: " + args[0]);
                        PrintUsage();
                        return 2;
                }
            }
            catch (IOException ioEx) when (IsLikelyFileInUse(ioEx))
            {
                Console.Error.WriteLine("Error: " + ioEx.Message);
                Console.Error.WriteLine("Hint: close the app that is using that file (File Explorer preview pane, Visual Studio, 7-Zip/WinRAR), or choose a different path and try again.");
                return 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Error: " + ex.Message);
                return 1;
            }
        }

        private static int RunZip(string[] args)
        {
            // zip <sourceFolder> <zipFilePath> <password> [--aes[=128|192|256]] [--overwrite]
            if (args.Length < 3)
            {
                PrintUsage();
                return 2;
            }

            string sourceFolder = args[0];
            string zipFilePath = args[1];
            string password = args[2];
            IEnumerable<string> options = args.Skip(3);
            int? aesKeySize = TryParseAesArg(options);
            bool overwrite = options.Any(a => string.Equals(a, "--overwrite", StringComparison.OrdinalIgnoreCase));

            if (!Directory.Exists(sourceFolder))
                throw new DirectoryNotFoundException("Source folder not found: " + sourceFolder);

            string zipDir = Path.GetDirectoryName(Path.GetFullPath(zipFilePath));
            if (!string.IsNullOrWhiteSpace(zipDir))
                Directory.CreateDirectory(zipDir);

            CreateZipFromFolder(sourceFolder, zipFilePath, password, aesKeySize, overwrite);
            Console.WriteLine("Created: " + zipFilePath);
            return 0;
        }

        private static int RunUnzip(string[] args)
        {
            // unzip <zipFilePath> <destinationFolder> <password> [--overwrite]
            if (args.Length < 3)
            {
                PrintUsage();
                return 2;
            }

            string zipFilePath = args[0];
            string destinationFolder = args[1];
            string password = args[2];
            bool overwrite = args.Skip(3).Any(a => string.Equals(a, "--overwrite", StringComparison.OrdinalIgnoreCase));

            if (!File.Exists(zipFilePath))
                throw new FileNotFoundException("Zip file not found: " + zipFilePath, zipFilePath);

            Directory.CreateDirectory(destinationFolder);
            ExtractZipToFolder(zipFilePath, destinationFolder, password, overwrite);
            Console.WriteLine("Extracted to: " + destinationFolder);
            return 0;
        }

        private static void CreateZipFromFolder(string sourceFolder, string zipFilePath, string password, int? aesKeySize, bool overwrite)
        {
            string sourceFullPath = EnsureTrailingSeparator(Path.GetFullPath(sourceFolder));
            string zipFullPath = Path.GetFullPath(zipFilePath);

            if (!overwrite && File.Exists(zipFullPath))
                throw new IOException("Zip already exists (use --overwrite): " + zipFullPath);

            string tempZipPath = zipFullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (FileStream fileStream = new FileStream(tempZipPath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read))
                using (ZipOutputStream zipStream = new ZipOutputStream(fileStream))
                {
                    zipStream.IsStreamOwner = true;
                    zipStream.UseZip64 = UseZip64.On;
                    zipStream.SetLevel(9);
                    zipStream.Password = password;

                    // Add directory entries (so empty dirs are preserved).
                    foreach (string directory in Directory.GetDirectories(sourceFullPath, "*", SearchOption.AllDirectories))
                    {
                        string entryName = ToZipEntryName(sourceFullPath, directory);
                        if (!entryName.EndsWith("/", StringComparison.Ordinal))
                            entryName += "/";

                        ZipEntry dirEntry = new ZipEntry(entryName)
                        {
                            DateTime = Directory.GetLastWriteTime(directory)
                        };
                        zipStream.PutNextEntry(dirEntry);
                        zipStream.CloseEntry();
                    }

                    byte[] buffer = new byte[DefaultBufferSize];
                    foreach (string filePath in Directory.GetFiles(sourceFullPath, "*", SearchOption.AllDirectories))
                    {
                        string fileFullPath = Path.GetFullPath(filePath);
                        if (string.Equals(fileFullPath, zipFullPath, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(fileFullPath, tempZipPath, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string entryName = ToZipEntryName(sourceFullPath, filePath);
                        FileInfo fileInfo = new FileInfo(filePath);

                        ZipEntry entry = new ZipEntry(entryName)
                        {
                            DateTime = fileInfo.LastWriteTime
                        };

                        if (aesKeySize.HasValue)
                            entry.AESKeySize = aesKeySize.Value;

                        zipStream.PutNextEntry(entry);

                        using (FileStream inputStream = File.OpenRead(filePath))
                        {
                            CopyStream(inputStream, zipStream, buffer);
                        }

                        zipStream.CloseEntry();
                    }

                    zipStream.Finish();
                }

                if (File.Exists(zipFullPath))
                    File.Delete(zipFullPath);

                File.Move(tempZipPath, zipFullPath);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempZipPath))
                        File.Delete(tempZipPath);
                }
                catch
                {
                    // Best-effort cleanup only.
                }
            }
        }

        private static void ExtractZipToFolder(string zipFilePath, string destinationFolder, string password, bool overwrite)
        {
            string destFullPath = EnsureTrailingSeparator(Path.GetFullPath(destinationFolder));

            using (FileStream fs = File.OpenRead(zipFilePath))
            using (ZipFile zipFile = new ZipFile(fs))
            {
                zipFile.Password = password;

                foreach (ZipEntry entry in zipFile)
                {
                    if (entry == null)
                        continue;

                    string entryName = entry.Name.Replace('/', Path.DirectorySeparatorChar);
                    string targetPath = Path.GetFullPath(Path.Combine(destFullPath, entryName));

                    if (!targetPath.StartsWith(destFullPath, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Blocked path traversal attempt: " + entry.Name);

                    if (entry.IsDirectory)
                    {
                        Directory.CreateDirectory(targetPath);
                        continue;
                    }

                    string targetDir = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(targetDir))
                        Directory.CreateDirectory(targetDir);

                    if (!overwrite && File.Exists(targetPath))
                        throw new IOException("File already exists (use --overwrite): " + targetPath);

                    using (Stream zipEntryStream = zipFile.GetInputStream(entry))
                    using (FileStream outputStream = File.Create(targetPath))
                    {
                        byte[] buffer = new byte[DefaultBufferSize];
                        CopyStream(zipEntryStream, outputStream, buffer);
                    }
                }
            }
        }

        private static void CopyStream(Stream input, Stream output, byte[] buffer)
        {
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, read);
            }
        }

        private static string ToZipEntryName(string sourceRootFullPathWithSep, string path)
        {
            string fullPath = Path.GetFullPath(path);
            if (!fullPath.StartsWith(sourceRootFullPathWithSep, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Path is outside source root: " + path);

            string relative = fullPath.Substring(sourceRootFullPathWithSep.Length);
            return relative.Replace('\\', '/');
        }

        private static string EnsureTrailingSeparator(string path)
        {
            if (path.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ||
                path.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                return path;

            return path + Path.DirectorySeparatorChar;
        }

        private static int? TryParseAesArg(IEnumerable<string> args)
        {
            // Accept: --aes, --aes=128, --aes=192, --aes=256
            foreach (string arg in args)
            {
                if (!arg.StartsWith("--aes", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (string.Equals(arg, "--aes", StringComparison.OrdinalIgnoreCase))
                    return 256;

                const string prefix = "--aes=";
                if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    string value = arg.Substring(prefix.Length);
                    int keySize;
                    if (int.TryParse(value, out keySize) && (keySize == 128 || keySize == 192 || keySize == 256))
                        return keySize;

                    throw new ArgumentException("Invalid AES key size. Use 128, 192, or 256.");
                }

                throw new ArgumentException("Invalid --aes argument. Use --aes or --aes=256.");
            }

            return null;
        }

        private static void PrintUsage()
        {
            Console.WriteLine("ZipDemo (SharpZipLib)");
            Console.WriteLine();
            Console.WriteLine("Zip a folder (with password):");
            Console.WriteLine("  ZipDemo.exe zip <sourceFolder> <zipFilePath> <password> [--aes[=128|192|256]] [--overwrite]");
            Console.WriteLine();
            Console.WriteLine("Unzip a file (with password):");
            Console.WriteLine("  ZipDemo.exe unzip <zipFilePath> <destinationFolder> <password> [--overwrite]");
        }

        private static bool IsLikelyFileInUse(IOException ex)
        {
            // Common Windows message: "The process cannot access the file ... because it is being used by another process."
            return ex.Message != null && ex.Message.IndexOf("being used by another process", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
