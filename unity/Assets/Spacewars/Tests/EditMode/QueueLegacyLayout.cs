using System;
using System.IO;
using System.Linq;
using Spacewars.Runtime;
namespace Spacewars.Tests.EditMode
{
    internal static class QueueLegacyLayout
    {
        // Positive prior queue codec fixture: v3 carried only TargetId among the
        // optional command constructor fields. Build its exact byte layout explicitly.
        internal static byte[] QueueFourToThree(byte[] domain)
        {
            int tag=Tag(domain,0x54514631);using(var input=new MemoryStream(domain))using(var r=new BinaryReader(input))using(var output=new MemoryStream())using(var w=new BinaryWriter(output)){
                w.Write(domain.Take(tag).ToArray());input.Position=tag;w.Write(r.ReadInt32());r.ReadInt32();w.Write(3);w.Write(r.ReadInt64());int count=r.ReadInt32();w.Write(count);
                void Text(){int size=r.ReadInt32();w.Write(size);if(size>=0)w.Write(r.ReadBytes(size));}
                for(int i=0;i<count;i++){w.Write(r.ReadBytes(48));Text();w.Write(r.ReadBytes(24));r.ReadBytes(20);w.Write(r.ReadInt32());r.ReadBytes(16);w.Write(r.ReadInt32());Text();w.Write(r.ReadBytes(16));bool location=r.ReadBoolean();w.Write(location);if(location){w.Write(r.ReadBytes(16));Text();}int ids=r.ReadInt32();w.Write(ids);w.Write(r.ReadBytes(ids*4));}
                w.Write(r.ReadBytes((int)(input.Length-input.Position)));return output.ToArray();
            }
        }
        internal static int InstalledLayoutTailBytes(NavigationSessionState state)=>12+4*((state.InstalledExecutionKeys?.Length??0)+(state.InstalledExecutionLayout?.Length??0));
        internal static int Tag(byte[] bytes,int tag){for(int k=0;k<bytes.Length-3;k++)if(BitConverter.ToInt32(bytes,k)==tag)return k;throw new ArgumentException("Missing test layout tag.");}
    }
}
