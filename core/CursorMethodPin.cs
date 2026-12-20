using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace MechanicusVr.Core
{
    // The reference is the SHA-256 pinned on-disk module, even if a preloader
    // rewrote a method in memory. Resolve the exact token, never scan for code.
    internal static class CursorMethodPin
    {
        public static bool Allowed(int build, string hash) =>
            build == GameBuild.Steam14431362 && hash == GameBuild.AssemblyCSharp14431362;

        public static bool Verified(int build, string path, params MethodInfo[] methods)
        {
            if (build != GameBuild.Steam14431362 || methods.Length == 0) return false;
            byte[] image = File.ReadAllBytes(path);
            using (var sha = SHA256.Create())
                if (!Allowed(build,BitConverter.ToString(sha.ComputeHash(image)).Replace("-",""))) return false;
            // BepInEx 5 already ships this reader. No additional game references.
            var reader = Type.GetType("Mono.Cecil.ModuleDefinition, Mono.Cecil",true);
            foreach (var method in methods)
                if (!SameBody(image,BodyOffset(reader,image,method),method.GetMethodBody()?.GetILAsByteArray()))
                    return false;
            return true;
        }

        public static int BodyOffset(Type reader, byte[] image, MethodInfo method)
        {
            using (var stream = new MemoryStream(image,false))
            using (var module = (IDisposable)reader.GetMethod("ReadModule",new[] { typeof(Stream) })
                .Invoke(null,new object[] { stream }))
            {
                if ((Guid)reader.GetProperty("Mvid").GetValue(module,null) != method.Module.ModuleVersionId)
                    throw new InvalidDataException("cursor module identity mismatch");
                var definition = reader.GetMethod("LookupToken",new[] { typeof(int) })
                    .Invoke(module,new object[] { method.MetadataToken });
                var type = definition.GetType();
                if ((string)type.GetProperty("Name").GetValue(definition,null) != method.Name ||
                    type.GetProperty("DeclaringType",BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance).GetValue(definition,null).ToString() != method.DeclaringType.FullName)
                    throw new InvalidDataException("cursor method identity mismatch");
                int rva = (int)type.GetProperty("RVA").GetValue(definition,null);
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var pe = reader.GetField("Image",fields).GetValue(module);
                var resolve = pe.GetType().GetMethod("ResolveVirtualAddress",fields,null,new[] { typeof(uint) },null);
                return checked((int)(uint)resolve.Invoke(pe,new object[] { (uint)rva }));
            }
        }

        // ECMA-335 II.25.4, tiny and fat managed method headers.
        public static bool SameBody(byte[] image, int offset, byte[] live)
        {
            if (image == null || offset < 0 || offset >= image.Length || live == null || live.Length == 0)
                return false;
            int size, header;
            if ((image[offset] & 3) == 2)
            {
                size = image[offset] >> 2;
                header = 1;
            }
            else if ((image[offset] & 3) == 3 && image.Length - offset >= 12)
            {
                header = (image[offset+1] >> 4) * 4;
                if (header < 12) return false;
                size = BitConverter.ToInt32(image,offset+4);
            }
            else return false;
            if (size != live.Length || image.Length - offset - header < size) return false;
            for (int i = 0; i < size; i++) if (image[offset+header+i] != live[i]) return false;
            return true;
        }
    }
}
