using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace DGame.PatchTools
{
    /// <summary>
    /// 核对热更 DLL 用到的引擎和框架类型、方法、字段在底包里是否都在。出底包时没人用到的会被 IL2CPP 裁掉，
    /// 热更后才用到就在手机上报“找不到方法”，Editor 和补丁的其他核对都查不出来。
    /// 查不出的：方法在、但缺 HybridCLR 调用桥接的写法，只能在设备上实际跑。
    /// </summary>
    public sealed class AotCheck
    {
        /// <summary>缺的一项和用到它的位置。</summary>
        public sealed class Missing
        {
            public string Name;
            public readonly List<string> Uses = new List<string>();
        }

        // LightProto 编进来的，b3-a1 里就没有；线上 b3-s4 一直带着，没有走到。只认这几个写法，多出别的照样拦下。
        private static readonly HashSet<string> s_known = new HashSet<string>
        {
            "System.Runtime.CompilerServices.Unsafe.AddByteOffset", "System.Runtime.CompilerServices.Unsafe.CopyBlockUnaligned",
            "System.Runtime.CompilerServices.Unsafe.InitBlockUnaligned", "System.Runtime.CompilerServices.Unsafe.IsNullRef",
            "System.Runtime.CompilerServices.Unsafe.NullRef"
        };

        private static readonly Dictionary<int, OperandType> s_operands = typeof(OpCodes).GetFields()
            .Select(field => field.GetValue(null)).OfType<OpCode>().ToDictionary(code => (int)(ushort)code.Value, code => code.OperandType);

        private sealed class TypeInfo
        {
            public string Base;
            public readonly HashSet<string> Members = new HashSet<string>();
        }

        // 程序集 → 类型全名 → 成员。
        private readonly Dictionary<string, Dictionary<string, TypeInfo>> m_stripped = new Dictionary<string, Dictionary<string, TypeInfo>>();
        private readonly SortedDictionary<string, Missing> m_missing = new SortedDictionary<string, Missing>(StringComparer.Ordinal);

        /// <summary>核对过多少处调用和字段读写。</summary>
        public int Checked { get; private set; }
        public Missing[] Results => m_missing.Values.ToArray();

        /// <param name="strippedDirectory">底包裁剪后的程序集目录。</param>
        /// <param name="names">热更程序集的文件名，如 <c>GameLogic.dll</c>。</param>
        /// <param name="files">与 <paramref name="names"/> 逐项对应的 DLL，扩展名不限。</param>
        /// <param name="symbolDirectory">同一次编译的 pdb 目录，用来给出文件和行；没有或对不上时只给调用它的方法。</param>
        public static AotCheck Run(string strippedDirectory, string[] names, string[] files, string symbolDirectory)
        {
            var check = new AotCheck();
            foreach (string file in Directory.GetFiles(strippedDirectory, "*.dll")) check.ReadStripped(file);
            var hot = new HashSet<string>(names.Select(Path.GetFileNameWithoutExtension));
            for (int i = 0; i < files.Length; i++)
                check.ReadHot(files[i], hot, Path.Combine(symbolDirectory, Path.ChangeExtension(names[i], ".pdb")));
            return check;
        }

        private void ReadStripped(string file)
        {
            using (var image = new PEReader(File.OpenRead(file)))
            {
                if (!image.HasMetadata) return;
                var reader = image.GetMetadataReader();
                var names = new Names(reader);
                var types = m_stripped[Path.GetFileNameWithoutExtension(file)] = new Dictionary<string, TypeInfo>();
                foreach (var handle in reader.TypeDefinitions)
                {
                    var type = reader.GetTypeDefinition(handle);
                    var info = types[names.Of(handle)] = new TypeInfo { Base = type.BaseType.IsNil ? null : names.Of(type.BaseType) };
                    foreach (var method in type.GetMethods())
                    {
                        var definition = reader.GetMethodDefinition(method);
                        info.Members.Add(Signature(reader.GetString(definition.Name), definition.DecodeSignature(names, null)));
                    }
                    foreach (var field in type.GetFields()) info.Members.Add(reader.GetString(reader.GetFieldDefinition(field).Name));
                }
            }
        }

        private void ReadHot(string file, HashSet<string> hot, string symbols)
        {
            using (var image = new PEReader(File.OpenRead(file)))
            using (var lines = OpenSymbols(image, symbols))
            {
                var reader = image.GetMetadataReader();
                var names = new Names(reader);
                // 只标在代码上的特性，运行时不会去取，缺了不报。
                var attributes = new HashSet<EntityHandle>(reader.CustomAttributes.Select(handle => reader.GetCustomAttribute(handle).Constructor));
                var absent = new Dictionary<EntityHandle, string>();
                foreach (var handle in reader.TypeReferences)
                {
                    string scope = names.AssemblyOf(handle);
                    if (scope == null || hot.Contains(scope)) continue;
                    if (Find(scope, names.Of(handle)) == null) absent[handle] = Note("类型 " + names.Of(handle));
                }
                foreach (var handle in reader.MemberReferences)
                {
                    if (attributes.Contains(handle)) continue;
                    var member = reader.GetMemberReference(handle);
                    string parent = Open(names.Of(member.Parent)), scope = names.AssemblyOf(member.Parent);
                    // 数组的方法由运行时提供；类型整个不在的，上面已经记了。
                    if (scope == null || hot.Contains(scope) || Find(scope, parent) == null) continue;
                    Checked++;
                    bool isField = member.GetKind() == MemberReferenceKind.Field;
                    string name = reader.GetString(member.Name);
                    string key = isField ? name : Signature(name, member.DecodeMethodSignature(names, null));
                    if (Has(scope, parent, key) || s_known.Contains(parent + "." + name)) continue;
                    absent[handle] = Note(isField ? "字段 " + parent + "." + name : "方法 " + parent + "." + Readable(key));
                }
                if (absent.Count == 0) return;
                Locate(image, reader, names, lines?.GetMetadataReader(), absent);
                foreach (var constructor in attributes)
                    if (constructor.Kind == HandleKind.MemberReference &&
                        absent.TryGetValue(reader.GetMemberReference((MemberReferenceHandle)constructor).Parent, out string type) &&
                        m_missing.TryGetValue(type, out var found) && found.Uses.Count == 0)
                        m_missing.Remove(type);
            }
        }

        private string Note(string name)
        {
            if (!m_missing.ContainsKey(name)) m_missing[name] = new Missing { Name = name };
            return name;
        }

        private TypeInfo Find(string assembly, string type)
        {
            if (m_stripped.TryGetValue(assembly, out var types) && types.TryGetValue(type, out var info)) return info;
            // 编译时引用的门面程序集（netstandard、UnityEngine）里没有实体，按全名到别的程序集找。
            foreach (var other in m_stripped.Values)
                if (other.TryGetValue(type, out info)) return info;
            return null;
        }

        private bool Has(string assembly, string type, string member)
        {
            for (var info = Find(assembly, type); info != null; info = info.Base == null ? null : Find(assembly, Open(info.Base)))
                if (info.Members.Contains(member)) return true;
            return false;
        }

        // 逐个方法体找用到缺项的指令。
        private void Locate(PEReader image, MetadataReader reader, Names names, MetadataReader lines, Dictionary<EntityHandle, string> absent)
        {
            foreach (var handle in reader.MethodDefinitions)
            {
                var method = reader.GetMethodDefinition(handle);
                if (method.RelativeVirtualAddress == 0) continue;
                var il = image.GetMethodBody(method.RelativeVirtualAddress).GetILReader();
                while (il.RemainingBytes > 0)
                {
                    int offset = il.Offset, code = il.ReadByte();
                    if (code == 0xFE) code = 0xFE00 | il.ReadByte();
                    var operand = s_operands[code];
                    switch (operand)
                    {
                        case OperandType.InlineNone: break;
                        case OperandType.ShortInlineBrTarget:
                        case OperandType.ShortInlineI:
                        case OperandType.ShortInlineVar: il.Offset += 1; break;
                        case OperandType.InlineVar: il.Offset += 2; break;
                        case OperandType.InlineI8:
                        case OperandType.InlineR: il.Offset += 8; break;
                        case OperandType.InlineSwitch:
                            int branches = il.ReadInt32();
                            il.Offset += 4 * branches;
                            break;
                        case OperandType.InlineField:
                        case OperandType.InlineMethod:
                        case OperandType.InlineTok:
                        case OperandType.InlineType:
                            var used = MetadataTokens.EntityHandle(il.ReadInt32());
                            if (used.Kind == HandleKind.MethodSpecification) used = reader.GetMethodSpecification((MethodSpecificationHandle)used).Method;
                            if (!absent.TryGetValue(used, out string name) && (used.Kind != HandleKind.MemberReference ||
                                !absent.TryGetValue(reader.GetMemberReference((MemberReferenceHandle)used).Parent, out name))) break;
                            string use = Line(lines, handle, offset) ?? names.Of(method.GetDeclaringType()) + "." + reader.GetString(method.Name);
                            if (!m_missing[name].Uses.Contains(use)) m_missing[name].Uses.Add(use);
                            break;
                        default: il.Offset += 4; break;
                    }
                }
            }
        }

        private static MetadataReaderProvider OpenSymbols(PEReader image, string file)
        {
            if (!File.Exists(file)) return null;
            var provider = MetadataReaderProvider.FromPortablePdbStream(File.OpenRead(file));
            var id = new BlobContentId(provider.GetMetadataReader().DebugMetadataHeader.Id);
            foreach (var entry in image.ReadDebugDirectory())
                if (entry.Type == DebugDirectoryEntryType.CodeView && image.ReadCodeViewDebugDirectoryData(entry).Guid == id.Guid) return provider;
            // 不是同一次编译的，行号会指错。
            provider.Dispose();
            return null;
        }

        // 文件从 Assets 或 Packages 写起，和仓库里 GameUnity 下的路径相同。
        private static string Line(MetadataReader lines, MethodDefinitionHandle method, int offset)
        {
            if (lines == null) return null;
            var points = lines.GetMethodDebugInformation(method).GetSequencePoints().Where(point => !point.IsHidden && point.Offset <= offset).ToArray();
            if (points.Length == 0) return null;
            var last = points[points.Length - 1];
            string file = lines.GetString(lines.GetDocument(last.Document).Name).Replace('\\', '/');
            int root = Math.Max(file.LastIndexOf("/Assets/", StringComparison.Ordinal), file.LastIndexOf("/Packages/", StringComparison.Ordinal));
            return (root < 0 ? file : file.Substring(root + 1)) + ":" + last.StartLine;
        }

        // 泛型类型的成员记在没有填参数的定义上。
        private static string Open(string type)
        {
            int arguments = type.IndexOf('<');
            return arguments < 0 ? type : type.Substring(0, arguments);
        }

        private static string Signature(string name, MethodSignature<string> signature) =>
            name + "`" + signature.GenericParameterCount + "(" + string.Join(", ", signature.ParameterTypes) + ") : " + signature.ReturnType;

        private static string Readable(string signature) => signature.Replace("`0(", "(");

        // 把元数据里的类型写成全名，两边写法相同才能比。
        private sealed class Names : ISignatureTypeProvider<string, object>
        {
            private readonly MetadataReader m_reader;

            public Names(MetadataReader reader) => m_reader = reader;

            public string Of(EntityHandle handle)
            {
                switch (handle.Kind)
                {
                    case HandleKind.TypeDefinition:
                        var definition = m_reader.GetTypeDefinition((TypeDefinitionHandle)handle);
                        return Join(definition.GetDeclaringType(), definition.Namespace, definition.Name);
                    case HandleKind.TypeReference:
                        var reference = m_reader.GetTypeReference((TypeReferenceHandle)handle);
                        return Join(reference.ResolutionScope.Kind == HandleKind.TypeReference ? reference.ResolutionScope : default, reference.Namespace, reference.Name);
                    case HandleKind.TypeSpecification:
                        return m_reader.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(this, null);
                    default: return "";
                }
            }

            private string Join(EntityHandle outer, StringHandle space, StringHandle name)
            {
                if (!outer.IsNil) return Of(outer) + "/" + m_reader.GetString(name);
                return space.IsNil ? m_reader.GetString(name) : m_reader.GetString(space) + "." + m_reader.GetString(name);
            }

            /// <summary>类型来自哪个程序集；本程序集里的、数组和泛型参数为空。</summary>
            public string AssemblyOf(EntityHandle handle)
            {
                if (handle.Kind == HandleKind.TypeSpecification)
                {
                    var blob = m_reader.GetBlobReader(m_reader.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
                    if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) return null;
                    blob.ReadByte();
                    handle = blob.ReadTypeHandle();
                }
                if (handle.Kind != HandleKind.TypeReference) return null;
                var scope = m_reader.GetTypeReference((TypeReferenceHandle)handle).ResolutionScope;
                return scope.Kind == HandleKind.TypeReference ? AssemblyOf(scope)
                    : scope.Kind == HandleKind.AssemblyReference ? m_reader.GetString(m_reader.GetAssemblyReference((AssemblyReferenceHandle)scope).Name) : null;
            }

            public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte kind) => Of(handle);
            public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte kind) => Of(handle);
            public string GetTypeFromSpecification(MetadataReader reader, object context, TypeSpecificationHandle handle, byte kind) => Of(handle);
            public string GetPrimitiveType(PrimitiveTypeCode code) => code.ToString();
            public string GetSZArrayType(string element) => element + "[]";
            public string GetArrayType(string element, ArrayShape shape) => element + "[" + new string(',', shape.Rank - 1) + "]";
            public string GetByReferenceType(string element) => element + "&";
            public string GetPointerType(string element) => element + "*";
            public string GetPinnedType(string element) => element;
            public string GetGenericInstantiation(string type, ImmutableArray<string> arguments) => type + "<" + string.Join(", ", arguments) + ">";
            public string GetGenericTypeParameter(object context, int index) => "!" + index;
            public string GetGenericMethodParameter(object context, int index) => "!!" + index;
            public string GetModifiedType(string modifier, string type, bool required) => type;
            public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
        }
    }
}
