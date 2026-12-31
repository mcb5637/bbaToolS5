using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace bbaLib
{
    public class BbaArchive : IEnumerable<BbaFile>, IDisposable
    {
        public const string ExternalMapFolder = "maps\\externalmap";
        public const string InfoXML = "maps\\externalmap\\info.xml";
        public const string ExternalMapMain = "graphics\\textures\\gui\\mappics\\externalmap.png";
        public const string ExternalMapLow = "graphics\\textureslow\\gui\\mappics\\externalmap.png";
        public const string ExternalMapMed = "graphics\\texturesmed\\gui\\mappics\\externalmap.png";

        internal readonly List<BbaFile> Contents = [];

        public IEnumerator<BbaFile> GetEnumerator()
        {
            return Contents.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return ((IEnumerable)Contents).GetEnumerator();
        }

        internal void AddFile(BbaFile f)
        {
            BbaFile? prev = GetFileByName(f.InternalPath);
            if (prev != null)
            {
                foreach (BbaFile c in Contents)
                {
                    if (c is BbaFileLink fl && fl.Linked == prev)
                        fl.Linked = f;
                }
            }
            RemoveFile(f.InternalPath);
            Contents.Add(f);
            f.SetCompressByExtension();
        }

        public BbaFile AddFileFromFilesystem(string path, string internalpath)
        {
            BbaFileFromFilesystem f = new()
            {
                InternalPath = FixPath(internalpath),
                SourceFilePath = path
            };
            AddFile(f);
            return f;
        }

        public BbaFile AddFileFromMem(byte[] data, string internalPath)
        {
            BbaFileFromMem f = new()
            {
                InternalPath = FixPath(internalPath),
                Data = data
            };
            AddFile(f);
            return f;
        }

        public BbaFile AddFileLink(string path, BbaFile to)
        {
            ArgumentNullException.ThrowIfNull(to);
            if (!Contents.Contains(to))
                throw new ArgumentException("to has to be in the archive");
            BbaFileLink f = new()
            {
                InternalPath = FixPath(path),
                Linked = to,
            };
            AddFile(f);
            return f;
        }

        public void AddFileLink(string path, string original)
        {
            BbaFile to = GetFileByName(original) ?? throw new ArgumentException($"{original} does not exist");
            AddFileLink(path, to);
        }

        public void SearchAndLinkDuplicates()
        {
            Dictionary<BbaFile, BbaFile> duplicates = [];
            for (int i = 0; i < Contents.Count; i++)
            {
                if (Contents[i] is BbaFileLink || duplicates.ContainsKey(Contents[i]))
                    continue;
                for (int j = i+1; j < Contents.Count; j++)
                {
                    if (Contents[j] is BbaFileLink || duplicates.ContainsKey(Contents[j]))
                        continue;
                    if (Contents[i].GetBytes().SequenceEqual(Contents[j].GetBytes()))
                        duplicates[Contents[j]] = Contents[i];
                }
            }
            foreach (var dup in duplicates)
            {
                AddFileLink(dup.Key.InternalPath, dup.Value);
            }
        }

        public void RemoveFile(string intName)
        {
            int i = Contents.FindIndex((x) => x.InternalPath.Equals(intName, StringComparison.OrdinalIgnoreCase));
            if (i >= 0)
            {
                Contents.RemoveAll((c) => c is BbaFileLink fl && fl.Linked == Contents[i]);

                Contents[i].Remove();
                Contents.RemoveAt(i);
            }
        }

        public void CopyFile(BbaFile f, string intName)
        {
            BbaFile copy = f.Clone();
            copy.InternalPath = FixPath(intName);
            AddFile(copy);
        }

        public bool RenameFile(string currName, string newName)
        {
            newName = FixPath(newName);
            RemoveFile(newName);
            int i = Contents.FindIndex((x) => x.InternalPath.Equals(currName, StringComparison.OrdinalIgnoreCase));
            if (i >= 0)
            {
                Contents[i].InternalPath = newName;
                return true;
            }
            return false;
        }

        public void SortFiles()
        {
            Contents.Sort();
        }

        private static string FixPath(string path)
        {
            return path.ToLower().Replace('/', '\\');
        }

        public BbaFile? GetFileByName(string name)
        {
            name = FixPath(name);
            return Contents.FirstOrDefault((x) => x.InternalPath.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        public void LoadToMemory(Func<BbaFile, bool>? select = null)
        {
            if (select == null)
                select = (_) => true;
            BbaFile? f = Get();
            while (f != null) {
                AddFileFromMem(f.GetBytes(), f.InternalPath);
                f = Get();
            }

            return;

            BbaFile? Get()
            {
                return Contents.FirstOrDefault((fi) => !(fi is BbaFileFromMem or BbaFileLink) && select(fi));
            }
        }

        public void WriteToBba(string file, Action<ProgressStatus>? prog, bool autoCompression, Func<string, bool?>? over)
        {
            if (over == null)
                over = (_) => false;
            file = Path.GetFullPath(file);
            if (File.Exists(file))
            {
                bool? o = over(file);
                if (o == true)
                {
                    LoadToMem();
                }
                else if (o == false)
                {
                    ReadBba(file, (i) => GetFileByName(i) == null, null);
                    LoadToMem();
                }
                else
                {
                    return;
                }
            }
            BbaWriter.WriteBba(this, file, prog, autoCompression);

            void LoadToMem()
            {
                LoadToMemory((f) => f is BbaFileFromArchive a && a.SourceFilePath == file);
            }
        }

        public void ReadBba(string file, Func<string, bool>? shouldAdd = null, Action<ProgressStatus>? prog = null)
        {
            file = Path.GetFullPath(file);
            BbaReader.ReadBba(file, this, shouldAdd, prog);
        }

        public void ReadBba(string file, string internalFile)
        {
            ReadBba(file, (x) => x.Equals(internalFile, StringComparison.OrdinalIgnoreCase), null);
        }

        public void WriteToFolder(string folder, Action<ProgressStatus>? prog, Func<string, bool?>? over)
        {
            if (prog == null)
                prog = (_) => { };
            if (over == null)
                over = (_) => false;
            if (Directory.Exists(folder))
            {
                bool? o = over(folder);
                if (o == true)
                    Directory.Delete(folder, true);
                else if (o == null)
                    return;
            }
            int total = Contents.Count;
            int current = 0;
            ProgressStatus stat = new()
            {
                Step = ProgressStatusStep.WriteFolderFile
            };
            bool removeLink = false;
            if (GetFileByName(FileLinksFile) == null)
            {
                byte[]? fl = CreateFileLinks();
                if (fl != null)
                {
                    removeLink = true;
                    AddFileFromMem(fl, FileLinksFile);
                }
            }
            foreach (BbaFile f in this)
            {
                string path = Path.Combine(folder, f.InternalPath);
                path = path.Replace('\\', Path.DirectorySeparatorChar);
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? throw new ArgumentException("somehow path got messed up"));
                using (FileStream w = new(path, FileMode.Create, FileAccess.Write))
                {
                    using Stream s = f.GetStream();
                    s.CopyTo(w);
                }
                current++;
                stat.Progress = 100 * current / total;
                stat.AdditionalString = f.InternalPath;
                prog(stat);
            }
            if (removeLink)
            {
                RemoveFile(FileLinksFile);
            }
        }

        public void ReadFromFolder(string folder, Action<ProgressStatus>? prog = null, bool ignoreHidden = false, string internalbase = "", Func<string, bool>? shouldAdd = null)
        {
            if (!Directory.Exists(folder))
                return;
            if (prog == null)
                prog = (_) => { };
            if (shouldAdd == null)
                shouldAdd = (_) => true;
            ProgressStatus stat = new()
            {
                Step = ProgressStatusStep.ReadFolderFile,
                Progress = 0
            };
            DirectoryInfo d = new(folder);
            ReadFromFolder(d, internalbase, prog, stat, ignoreHidden, shouldAdd);
            BbaFile? filel = GetFileByName(FileLinksFile);
            if (filel != null)
            {
                ResolveFileLinks(filel.GetBytes());
                RemoveFile(FileLinksFile);
            }
        }

        private void ReadFromFolder(DirectoryInfo d, string inter, Action<ProgressStatus> prog, ProgressStatus stat, bool ignorehidden, Func<string, bool> shouldAdd)
        {
            foreach (FileInfo i in d.GetFiles())
            {
                if (ignorehidden && (i.Attributes & FileAttributes.Hidden) == FileAttributes.Hidden)
                    continue;
                if (!shouldAdd(i.FullName))
                    continue;
                string internalpath = Path.Combine(inter, i.Name);
                AddFileFromFilesystem(i.FullName, internalpath);
                stat.AdditionalString = internalpath;
                prog(stat);
            }
            foreach (DirectoryInfo d2 in d.GetDirectories())
            {
                if (ignorehidden && (d2.Attributes & FileAttributes.Hidden) == FileAttributes.Hidden)
                    continue;
                ReadFromFolder(d2, Path.Combine(inter, d2.Name), prog, stat, ignorehidden, shouldAdd);
            }
        }

        public void Clear()
        {
            foreach (BbaFile f in this)
                f.Remove();
            Contents.Clear();
        }

        ~BbaArchive()
        {
            Clear();
        }

        public void Dispose()
        {
            Clear();
        }

        private byte[]? CreateFileLinks()
        {
            List<FileLink> l = [];
            foreach (BbaFile f in this)
            {
                if (f is BbaFileLink lf)
                {
                    l.Add(new FileLink()
                    {
                        From = lf.Linked.InternalPath,
                        To = lf.InternalPath,
                    });
                }
            }
            if (l.Count == 0)
                return null;
            return JsonSerializer.SerializeToUtf8Bytes(l, SourceGenerationContext.Default.ListFileLink);
        }
        private void ResolveFileLinks(byte[] links)
        {
            List<FileLink>? l = JsonSerializer.Deserialize(links, SourceGenerationContext.Default.ListFileLink);
            if (l == null)
                return;
            foreach (FileLink f in l)
            {
                AddFileLink(f.To, f.From);
            }
        }
        public const string FileLinksFile = "FileLinks.json";

        public S5MapInfo? MapInfo
        {
            get
            {
                BbaFile? f = GetFileByName(InfoXML);
                if (f == null)
                    return null;
                using Stream s = f.GetStream();
                return S5MapInfo.FromXML(s);
            }
            set
            {
                if (value == null)
                {
                    RemoveFile(InfoXML);
                    return;
                }
                using MemoryStream s = new();
                value.ToXML(s);
                AddFileFromMem(s.GetBuffer(), InfoXML);
            }
        }
        public Stream? MinimapTexture => GetFileByName(ExternalMapMain)?.GetStream();

        private void SetMinimapTextureLinks(BbaFile f)
        {
            AddFileLink(ExternalMapLow, f);
            AddFileLink(ExternalMapMed, f);
        }
        public BbaFile SetMinimapTextureFromFilesystem(string file)
        {
            BbaFile f = AddFileFromFilesystem(file, ExternalMapMain);
            SetMinimapTextureLinks(f);
            return f;
        }
        public BbaFile SetMinimapTextureFromMem(byte[] b)
        {
            BbaFile f = AddFileFromMem(b, ExternalMapMain);
            SetMinimapTextureLinks(f);
            return f;
        }

        public static string ModPackXml(string modname)
        {
            return $"modpack\\{modname}\\modpack.xml";
        }
        public S5ModPackInfo? GetModPackInfo(string modname)
        {
            BbaFile? f = GetFileByName(ModPackXml(modname));
            if (f == null)
                return null;
            using Stream s = f.GetStream();
            return S5ModPackInfo.FromXML(s);
        }
        public void SetModPackInfo(string modname, S5ModPackInfo? i)
        {
            string n = ModPackXml(modname);
            if (i == null)
            {
                RemoveFile(n);
                return;
            }
            using MemoryStream s = new();
            i.ToXML(s);
            AddFileFromMem(s.GetBuffer(), n);
        }

        public bool ImportFolderMap(string path, Action<string>? msgHandler = null)
        {
            if (msgHandler == null)
                msgHandler = _ => { };

            AddFileFromFilesystem(path, InfoXML);
            S5MapInfo? i = MapInfo;
            if (i == null)
            {
                msgHandler("mapinfo seems invalid");
                return false;
            }

            string? folder = Path.GetDirectoryName(path);
            if (folder == null)
            {
                msgHandler("folder of path is null?");
                return false;
            }
            string mappreview = i.MiniMapTextureName;
            string maptexturefolder = $"maps\\user\\{Path.GetFileName(folder)}\\";
            if (mappreview.StartsWith(maptexturefolder))
            {
                mappreview = mappreview.Replace(maptexturefolder, "");
                mappreview = Path.Combine(folder, mappreview);
                mappreview = Path.ChangeExtension(mappreview, "png");
            }
            else
            {
                msgHandler("map preview not found (the path in the info.xml is invalid). please add one via Replace Map Image.");
            }
            ReadFromFolder(folder, null, true, ExternalMapFolder, (n) => n != mappreview && n != path);
            if (File.Exists(mappreview))
            {
                SetMinimapTextureFromFilesystem(mappreview);
            }
            else
            {
                msgHandler("map preview not found (file does not exist). please add one via Replace Map Image.");
            }
            i.MiniMapTextureName = "data\\graphics\\Textures\\GUI\\MapPics\\externalmap";
            MapInfo = i;
            return true;
        }

        public const string TexturesMain = "graphics\\textures\\";
        public const string TexturesLow = "graphics\\textureslow\\";
        public const string TexturesMed = "graphics\\texturesmed\\";
        public void AutoLinkTextures()
        {
            List<BbaFile> tex = [.. Contents.Where((e) => e.InternalPath.StartsWith(TexturesMain))];
            foreach (var f in tex)
            {
                var n = f.InternalPath.Remove(0, TexturesMain.Length);
                var l = TexturesLow + n;
                if (GetFileByName(l) == null)
                    AddFileLink(l, f);
                var m = TexturesMed + n;
                if (GetFileByName(m) == null)
                    AddFileLink(m, f);
            }
        }
    }
    internal class FileLink
    {
        public required string From { get; set; }
        public required string To { get; set; }
    }
    [JsonSourceGenerationOptions(WriteIndented = true)]
    [JsonSerializable(typeof(List<FileLink>))]
    internal partial class SourceGenerationContext : JsonSerializerContext
    {
    }
}
