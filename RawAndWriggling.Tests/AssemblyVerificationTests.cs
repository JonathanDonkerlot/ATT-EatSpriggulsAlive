using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Xunit;

namespace RawAndWriggling.Tests
{
    public sealed class AssemblyVerificationTests
    {
        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "RawAndWriggling.sln")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }

            throw new InvalidOperationException("Could not locate RawAndWriggling.sln root directory.");
        }

        [Fact]
        public void CompiledModDll_ResolvesAllGameReferencesAndConcreteHarmonyTargets()
        {
            string repoRoot = FindRepoRoot();
            string releaseDir = Path.Combine(repoRoot, "RawAndWriggling", "bin", "Release", "net472");
            string modDll = Path.Combine(releaseDir, "RawAndWriggling.dll");
            Assert.True(File.Exists(modDll), $"Release RawAndWriggling.dll not found at '{modDll}'.");

            // Ensure no external mod or core DLLs are required alongside RawAndWriggling.dll.
            Assert.False(File.Exists(Path.Combine(releaseDir, "RawAndWriggling.Core.dll")));
            Assert.False(File.Exists(Path.Combine(releaseDir, "Root.Township.dll")));

            string gameRoot = Path.GetFullPath(Path.Combine(repoRoot, "..", ".."));
            string rootTownshipPath = Path.Combine(gameRoot, "A Township Tale_Data", "Managed", "Root.Township.dll");
            Assert.True(File.Exists(rootTownshipPath), $"Root.Township.dll not found at '{rootTownshipPath}'.");

            using var modAsm = AssemblyDefinition.ReadAssembly(modDll);
            using var gameAsm = AssemblyDefinition.ReadAssembly(rootTownshipPath);

            // 1. Verify expected references only (no RagdollLib, no Core.dll, no NuGet leaks).
            string[] allowedPrefixes =
            {
                "mscorlib",
                "System",
                "netstandard",
                "MelonLoader",
                "0Harmony",
                "Root.Township",
                "Alta.",
                "UnityEngine"
            };

            foreach (AssemblyNameReference reference in modAsm.MainModule.AssemblyReferences)
            {
                Assert.True(
                    allowedPrefixes.Any(p => reference.Name.StartsWith(p, StringComparison.Ordinal)),
                    $"Unexpected assembly reference '{reference.Name}' in RawAndWriggling.dll.");
            }

            // 2. Verify MelonLoader assembly attributes.
            CustomAttribute infoAttr = modAsm.CustomAttributes.FirstOrDefault(a => a.AttributeType.Name == "MelonInfoAttribute");
            Assert.NotNull(infoAttr);
            Assert.Equal("Raw & Wriggling", infoAttr.ConstructorArguments[1].Value);
            Assert.Equal("1.1.0", infoAttr.ConstructorArguments[2].Value);

            Assert.Contains(modAsm.CustomAttributes, a => a.AttributeType.Name == "MelonGameAttribute");

            // 3. Verify all Root.Township type references resolve.
            foreach (TypeReference tr in modAsm.MainModule.GetTypeReferences())
            {
                TypeReference elem = tr.GetElementType();
                if (elem.Scope is not AssemblyNameReference scope || scope.Name != "Root.Township")
                    continue;

                TypeDefinition resolved = gameAsm.MainModule.GetType(elem.FullName);
                Assert.True(resolved != null, $"Referenced type '{elem.FullName}' missing in Root.Township.dll.");
            }

            // 4. Verify all member references on Root.Township resolve cleanly.
            foreach (MemberReference mr in modAsm.MainModule.GetMemberReferences())
            {
                TypeReference declRef = mr.DeclaringType?.GetElementType();
                if (declRef?.Scope is not AssemblyNameReference scope || scope.Name != "Root.Township")
                    continue;

                TypeDefinition decl = gameAsm.MainModule.GetType(declRef.FullName);
                Assert.True(decl != null, $"Declaring type '{declRef.FullName}' missing in Root.Township.dll.");

                if (mr is MethodReference methodRef)
                {
                    bool exists = decl.Methods.Any(m =>
                        m.Name == methodRef.Name &&
                        m.Parameters.Count == methodRef.Parameters.Count);
                    Assert.True(exists, $"Referenced method '{decl.FullName}.{methodRef.Name}({methodRef.Parameters.Count})' missing in Root.Township.dll.");
                }
                else if (mr is FieldReference fieldRef)
                {
                    bool exists = decl.Fields.Any(f => f.Name == fieldRef.Name);
                    Assert.True(exists, $"Referenced field '{decl.FullName}.{fieldRef.Name}' missing in Root.Township.dll.");
                }
            }

            // 5. Verify ALL 16 Harmony patch targets exist AND are concrete (HasBody && !IsAbstract).
            AssertPatchableMethodExists(gameAsm, "Alta.Networking.NetworkRigidbody", "PrepareForWrite", 1);
            AssertPatchableMethodExists(gameAsm, "Alta.Networking.NetworkRigidbody", "ClientUpdate", 0);
            AssertPatchableMethodExists(gameAsm, "Alta.Networking.NetworkRigidbody", "ApplySerializedValues", 1);
            AssertPatchableMethodExists(gameAsm, "Alta.Pathfinding.Walker", "FixedUpdate", 0);
            AssertPatchableMethodExists(gameAsm, "Alta.Intelligence.Agent", "Alta.Intelligence.ILinkedAgent.CheckChange", 0);
            AssertPatchableMethodExists(gameAsm, "Alta.Intelligence.Agent", "Alta.Intelligence.ILinkedAgent.UpdateAgent", 0);
            AssertPatchableMethodExists(gameAsm, "Alta.Intelligence.Spriggull", "BeginFlail", 1);
            AssertPatchableMethodExists(gameAsm, "Interactor", "CheckHold", 1);
            AssertPatchableMethodExists(gameAsm, "Interactor", "StartInteract", 4);
            AssertPatchableMethodExists(gameAsm, "Interactor", "SyncStart", 3);
            AssertPatchableMethodExists(gameAsm, "Interactor", "SyncStartGrabPoint", 3);
            AssertPatchableMethodExists(gameAsm, "EdibleObject", "StartEat", 2);
            AssertPatchableMethodExists(gameAsm, "HealthObject", "OnKilled", 0);
            AssertPatchableMethodExists(gameAsm, "Alta.Networking.NetworkEntity", "OnDestroyedByScene", 1);
            AssertPatchableMethodExists(gameAsm, "Alta.Networking.NetworkEntity", "OnDestroy", 0);
            AssertPatchableMethodExists(gameAsm, "PooledObject", "OnReleased", 0);

            // 6. Verify private fields accessed via AccessTools.FieldRefAccess.
            AssertFieldExists(gameAsm, "HandGestureController", "gripAxis");
            AssertFieldExists(gameAsm, "HandGestureController", "isFreeGestureMode");
            AssertFieldExists(gameAsm, "HandGestureController", "skeletonInput");
            AssertFieldExists(gameAsm, "Alta.Intelligence.Spriggull", "beak");
            AssertFieldExists(gameAsm, "Alta.Intelligence.Agent", "eventMap");
            AssertFieldExists(gameAsm, "Alta.Impact.ImpactDetector", "detectorCentral");
            AssertFieldExists(gameAsm, "Alta.Impact.ImpactDetector", "syncImpact");
        }

        private static void AssertPatchableMethodExists(AssemblyDefinition asm, string typeName, string methodName, int paramCount)
        {
            TypeDefinition type = asm.MainModule.GetType(typeName);
            Assert.True(type != null, $"Type '{typeName}' not found.");

            MethodDefinition method = type.Methods.FirstOrDefault(m =>
                m.Name == methodName &&
                m.Parameters.Count == paramCount);

            Assert.True(method != null, $"Method '{typeName}.{methodName}({paramCount})' not found.");
            Assert.False(method.IsAbstract, $"Harmony target '{typeName}.{methodName}' must not be abstract.");
            Assert.True(method.HasBody, $"Harmony target '{typeName}.{methodName}' must have a method body.");
        }

        private static void AssertFieldExists(AssemblyDefinition asm, string typeName, string fieldName)
        {
            TypeDefinition type = asm.MainModule.GetType(typeName);
            Assert.True(type != null, $"Type '{typeName}' not found.");
            Assert.True(
                type.Fields.Any(f => f.Name == fieldName),
                $"Field '{typeName}.{fieldName}' not found.");
        }
    }
}
