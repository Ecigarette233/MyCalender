using System;
using System.IO;
using System.Security.Cryptography;

// Also compiled into Uninstall.exe by the .NET Framework compiler.
namespace MyCalender
{
    internal static class TunnelFiles
    {
        const string ClientHash="C1A06B0EE0F6F5C50EEF66069D97A1936188420717F20F9461E39D5F127932A4";
        internal const int Size=26949120;

        internal static string Client(string root)
        {
            string plugins=Path.Combine(root,"Plugins");
            string folder=Path.Combine(plugins,"ChatGPT");
            string file=Path.Combine(folder,"tunnel-client.exe");
            foreach(string path in new[]{plugins,folder,file})
            {
                try
                {
                    if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                        throw new IOException("组件路径包含链接，已停止操作。");
                }
                catch(FileNotFoundException) { break; }
                catch(DirectoryNotFoundException) { break; }
            }
            return file;
        }

        internal static string Digest(Stream stream)
        {
            using(var hash=SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");
        }

        internal static bool Valid(Stream stream)
        {
            return stream.Length==Size && Digest(stream)==ClientHash;
        }

        // Leave unrelated files, modified binaries and linked directories alone.
        internal static bool Remove(string root)
        {
            string file=Client(root);
            if(!File.Exists(file)) return true;
            using(var input=File.OpenRead(file))
                if(!Valid(input)) return false;
            File.Delete(file);
            var dir=new DirectoryInfo(Path.Combine(root,"Plugins","ChatGPT"));
            if(dir.GetFileSystemInfos().Length==0) dir.Delete();
            dir=new DirectoryInfo(Path.Combine(root,"Plugins"));
            if(dir.GetFileSystemInfos().Length==0) dir.Delete();
            return true;
        }
    }
}
