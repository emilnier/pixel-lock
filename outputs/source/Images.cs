using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PixelLock
{
    internal sealed class Album
    {
        internal const string Patterns = "*.png;*.jpg;*.jpeg;*.jfif;*.bmp;*.gif;*.tif;*.tiff;*.webp";
        private static readonly HashSet<string> Extensions = new HashSet<string>(
            Patterns.Split(';').Select(pattern => pattern.Substring(1)), StringComparer.OrdinalIgnoreCase);
        internal readonly string[] Paths;
        internal readonly int Start;

        private Album(string[] paths, int start) { Paths = paths; Start = start; }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int StrCmpLogicalW(string a, string b);

        private static int ComparePaths(string a, string b)
        {
            int order = StringComparer.OrdinalIgnoreCase.Compare(Path.GetDirectoryName(a), Path.GetDirectoryName(b));
            if (order == 0) order = StrCmpLogicalW(Path.GetFileName(a), Path.GetFileName(b));
            return order != 0 ? order : StringComparer.Ordinal.Compare(a, b);
        }

        private static bool Supported(string path) { return Extensions.Contains(Path.GetExtension(path)); }

        internal static Album Open(string[] input)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string selected = null;
            foreach (var entry in input)
            {
                var path = Path.GetFullPath(entry);
                if (File.Exists(path) && Supported(path))
                {
                    paths.Add(path);
                    if (input.Length != 1) continue;
                    selected = path;
                    path = Path.GetDirectoryName(path);
                }
                if (!Directory.Exists(path)) continue;
                try
                {
                    foreach (var file in Directory.EnumerateFiles(path))
                        if (Supported(file)) paths.Add(file);
                }
                catch (UnauthorizedAccessException) { if (selected == null) throw; }
                catch (IOException) { if (selected == null) throw; }
            }
            var sorted = paths.ToArray();
            Array.Sort(sorted, ComparePaths);
            return new Album(sorted, selected == null ? 0 :
                Array.FindIndex(sorted, p => StringComparer.OrdinalIgnoreCase.Equals(p, selected)));
        }

        internal int Next(int index, int direction)
        {
            return (int)(((long)index + direction + Paths.Length) % Paths.Length);
        }

        internal Album Without(int index)
        {
            if (Paths.Length == 1) return null;
            var remaining = new string[Paths.Length - 1];
            Array.Copy(Paths, remaining, index);
            Array.Copy(Paths, index + 1, remaining, index, remaining.Length - index);
            return new Album(remaining, index % remaining.Length);
        }
    }

    internal static class ImageFile
    {
        internal static long Bytes(BitmapSource image)
        {
            return (long)image.PixelWidth * image.PixelHeight * Math.Max(4, (image.Format.BitsPerPixel + 7) / 8);
        }

        private static int Orientation(BitmapFrame header)
        {
            try
            {
                var metadata = header.Metadata as BitmapMetadata;
                if (metadata == null) return 1;
                foreach (string query in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}" })
                {
                    var value = metadata.GetQuery(query);
                    if (value is ushort) return (ushort)value;
                }
            }
            catch (NotSupportedException) { }
            catch (ArgumentException) { }
            catch (COMException) { }
            return 1;
        }

        // Reserve the budget check for speculative decoding. An explicitly selected frame always opens.
        internal static BitmapSource Read(string path, long budget)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var header = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation,
                                                  BitmapCacheOption.None).Frames[0];
                if (Bytes(header) > budget) return null;
                var orientation = Orientation(header);
                stream.Position = 0;
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.StreamSource = stream;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();
                Matrix matrix;
                switch (orientation)
                {
                    case 2: matrix = new Matrix(-1, 0, 0, 1, 0, 0); break;
                    case 3: matrix = new Matrix(-1, 0, 0, -1, 0, 0); break;
                    case 4: matrix = new Matrix(1, 0, 0, -1, 0, 0); break;
                    case 5: matrix = new Matrix(0, 1, 1, 0, 0, 0); break;
                    case 6: matrix = new Matrix(0, 1, -1, 0, 0, 0); break;
                    case 7: matrix = new Matrix(0, -1, -1, 0, 0, 0); break;
                    case 8: matrix = new Matrix(0, -1, 1, 0, 0, 0); break;
                    default: return bitmap;
                }
                var oriented = new TransformedBitmap(bitmap, new MatrixTransform(matrix));
                oriented.Freeze();
                return oriented;
            }
        }
    }

    internal sealed class FrameLoader : IDisposable
    {
        private const long CacheBudget = 192L * 1024 * 1024;
        private readonly object gate = new object();
        private readonly Dictionary<int, BitmapSource> cache = new Dictionary<int, BitmapSource>();
        private readonly Action<Album, int, BitmapSource, string> ready;
        private Album album;
        private int selected, revision;
        private bool stopped;

        internal FrameLoader(Action<Album, int, BitmapSource, string> ready)
        {
            this.ready = ready;
            var worker = new Thread(Run) { IsBackground = true, Name = "Pixel Lock image decoder" };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        internal BitmapSource Request(Album newAlbum, int index)
        {
            lock (gate)
            {
                if (album != newAlbum) cache.Clear();
                album = newAlbum;
                selected = index;
                foreach (var key in cache.Keys.Where(k => !NearSelection(k)).ToArray()) cache.Remove(key);
                revision++;
                Monitor.Pulse(gate);
                BitmapSource hit;
                cache.TryGetValue(index, out hit);
                return hit;
            }
        }

        private bool NearSelection(int index)
        {
            return index == selected || index == album.Next(selected, 1) || index == album.Next(selected, -1);
        }

        private void Run()
        {
            int seen = 0;
            while (true)
            {
                Album current;
                int index;
                lock (gate)
                {
                    while (!stopped && revision == seen) Monitor.Wait(gate);
                    if (stopped) return;
                    seen = revision;
                    current = album;
                    index = selected;
                }
                if (current == null) continue;
                var candidates = new[] { index, current.Next(index, 1), current.Next(index, -1) };
                foreach (var candidate in candidates.Distinct())
                {
                    long budget;
                    lock (gate)
                    {
                        if (stopped || seen != revision) break;
                        if (cache.ContainsKey(candidate)) continue;
                        budget = candidate == index ? long.MaxValue : CacheBudget - cache.Values.Sum(image => ImageFile.Bytes(image));
                    }
                    if (budget <= 0) continue;
                    BitmapSource bitmap = null;
                    string error = null;
                    try { bitmap = ImageFile.Read(current.Paths[candidate], budget); }
                    catch (Exception ex) { error = ex.Message; }
                    lock (gate)
                    {
                        if (stopped) return;
                        if (current != album || !NearSelection(candidate)) continue;
                        if (bitmap != null)
                        {
                            if (candidate == selected && cache.Values.Sum(image => ImageFile.Bytes(image)) + ImageFile.Bytes(bitmap) > CacheBudget)
                                cache.Clear();
                            cache[candidate] = bitmap;
                        }
                        if (candidate == selected && (bitmap != null || error != null))
                            ready(current, candidate, bitmap, error);
                    }
                }
            }
        }

        public void Dispose()
        {
            lock (gate) { stopped = true; cache.Clear(); Monitor.Pulse(gate); }
        }
    }
}
