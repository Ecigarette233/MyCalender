using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MyCalender;

internal static class TunnelProfile
{
    private const string Prefix="MyCalender1:";

    internal static Guid Save(string root,string id,string key,AiPermission? permission=null)
    {
        string path=TunnelFiles.Profile(root);
        if(id.Contains("\n") || key.Contains("\n")) throw new InvalidDataException();
        var trust=permission==null ? Guid.Empty : Guid.NewGuid();
        byte[] clear=Encoding.UTF8.GetBytes(id+"\n"+key+"\n"+trust+"\n"+permission);
        byte[] encrypted;
        try { encrypted=ProtectedData.Protect(clear,null,DataProtectionScope.CurrentUser); }
        finally { Array.Clear(clear,0,clear.Length); }
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,Prefix+Convert.ToBase64String(encrypted));
            if(File.Exists(path)) File.Replace(temp,path,null);
            else File.Move(temp,path);
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
        return trust;
    }

    internal sealed record Saved(string Id,string Key,Guid Trust,AiPermission? Permission)
    {
        internal bool Approved(Settings prefs)=>Trust!=Guid.Empty && Trust==prefs.TunnelTrust && Permission==prefs.AiDefault;
        public override string ToString()=>"Protected tunnel profile";
    }

    internal static Saved? Load(string root)
    {
        string path=TunnelFiles.Profile(root);
        if(!File.Exists(path)) return null;
        byte[] encrypted=Convert.FromBase64String(File.ReadAllText(path).Substring(Prefix.Length));
        byte[] clear=ProtectedData.Unprotect(encrypted,null,DataProtectionScope.CurrentUser);
        try
        {
            var fields=Encoding.UTF8.GetString(clear).Split('\n');
            if(fields.Length is not (2 or 4) || fields[0].Length==0 || fields[1].Length==0) throw new InvalidDataException();
            if(fields.Length==4 && Guid.TryParse(fields[2],out var token) &&
                Enum.TryParse<AiPermission>(fields[3],out var mode) && Enum.IsDefined(typeof(AiPermission),mode))
                return new Saved(fields[0],fields[1],token,mode);
            return new Saved(fields[0],fields[1],Guid.Empty,null);
        }
        finally { Array.Clear(clear,0,clear.Length); }
    }
}
