using System;
using System.IO;

namespace YeguoModules.Services.Catalog
{
    // Immutable description of one resource. Bytes are acquired only on a decode/cache miss.
    public sealed class GameVisualAssetSource
    {
        private readonly NativeGameAssetIndex native;
        private readonly string nativeKey;
        private readonly string nativeIdentity;
        public string LocalPath { get; private set; }

        internal GameVisualAssetSource(NativeGameAssetIndex native,string nativeKey,string identity,string localPath)
        {
            this.native=native;this.nativeKey=nativeKey;nativeIdentity=identity;LocalPath=localPath;
        }

        public bool IsNative { get { return nativeIdentity!=null; } }
        public bool IsAvailable
        {
            get
            {
                if(IsNative&&native.GetIdentity(nativeKey)!=null)return true;
                try{return File.Exists(LocalPath)&&new FileInfo(LocalPath).Length>=8;}
                catch(IOException){return false;}
                catch(UnauthorizedAccessException){return false;}
            }
        }
        public string Identity
        {
            get
            {
                if(IsNative)return "cef|"+nativeIdentity;
                return "file|"+LocalPath+"|"+File.GetLastWriteTimeUtc(LocalPath).Ticks;
            }
        }

        public Stream OpenRead()
        {
            if(IsNative)
            {
                byte[] data=native.Read(nativeKey);
                if(data!=null)return new MemoryStream(data,false);
            }
            if(!File.Exists(LocalPath))return null;
            return new FileStream(LocalPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        }

        public byte[] ReadAllBytes()
        {
            if(IsNative)
            {
                byte[] data=native.Read(nativeKey);
                if(data!=null)return data;
            }
            return File.Exists(LocalPath)?File.ReadAllBytes(LocalPath):null;
        }
    }
}