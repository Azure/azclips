// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Reflection;

namespace Scenario.Tests;

/// <summary>
/// Guards the Category=Live selection contract using metadata only. Never construct scenario
/// classes, instantiate their custom Fact attributes, resolve profiles, or invoke their methods.
/// </summary>
public class LiveTestCatalogTests
{
    // Eligibility is reviewed per method, including helpers that choose real auth and cleanup.
    // Keep this independent allowlist: a live-looking name or UsesLiveServices alone proves nothing.
    private static readonly (Type Type, string Method, string Module)[] s_reviewedLiveMethods =
    [
        (typeof(GroupCreateScenarioTests), nameof(GroupCreateScenarioTests.CreatesResourceGroup), "Resources"),
        (typeof(GroupDeleteScenarioTests), nameof(GroupDeleteScenarioTests.CreatesAndDeletesResourceGroup), "Resources"),
        (typeof(GroupExistsScenarioTests), nameof(GroupExistsScenarioTests.ReportsExistingAndDeletedResourceGroup), "Resources"),
        (typeof(GroupReadScenarioTests), nameof(GroupReadScenarioTests.ShowsAndListsResourceGroup), "Resources"),
        (typeof(GroupUpdateScenarioTests), nameof(GroupUpdateScenarioTests.CreatesUpdatesAndDeletesResourceGroup), "Resources"),
        (typeof(DeploymentGroupLifecycleScenarioTests), nameof(DeploymentGroupLifecycleScenarioTests.ValidateWhatIfCreateShowListExportCancelDeleteDeployment), "Resources"),
        (typeof(DeploymentOperationScenarioTests), nameof(DeploymentOperationScenarioTests.CreateDeploymentThenListAndShowOperations), "Resources"),
        (typeof(SubscriptionDeploymentScenarioTests), nameof(SubscriptionDeploymentScenarioTests.ValidateWhatIfCreateShowListExportCancelDeleteSubscriptionDeployment), "Resources"),
        (typeof(TenantDeploymentScenarioTests), nameof(TenantDeploymentScenarioTests.TenantDeploymentLifecycle), "Resources"),
        (typeof(TenantDeploymentScenarioTests), nameof(TenantDeploymentScenarioTests.TenantDeploymentWhatIf), "Resources"),
        (typeof(TenantDeploymentScenarioTests), nameof(TenantDeploymentScenarioTests.TenantDeploymentFromTemplateSpecWithParametersFile), "Resources"),
        (typeof(VMNetworkScenarioTests), nameof(VMNetworkScenarioTests.AddressPrefixesOnly_DefaultsSubnetAddressPrefix), "Compute"),
        (typeof(VMNetworkScenarioTests), nameof(VMNetworkScenarioTests.SubnetAddressPrefixesOnly_DefaultsAddressPrefixes), "Compute"),
        (typeof(VMNetworkScenarioTests), nameof(VMNetworkScenarioTests.SubnetOutsideAddressPrefixes_IsRejectedByArm), "Compute"),
        (typeof(VmCreateScenarioTests), nameof(VmCreateScenarioTests.CreatesVirtualMachine), "Compute"),
        (typeof(VmLifecycleScenarioTests), nameof(VmLifecycleScenarioTests.CreateListShowStopDeallocateStartDeleteVirtualMachine), "Compute"),
        (typeof(ManagedServiceIdentityLifecycleScenarioTests), nameof(ManagedServiceIdentityLifecycleScenarioTests.CreateListShowUpdateDeleteIdentity), "ManagedServiceIdentity"),
        (typeof(FederatedCredentialLifecycleScenarioTests), nameof(FederatedCredentialLifecycleScenarioTests.CreateListShowUpdateDeleteFederatedCredential), "ManagedServiceIdentity"),
        (typeof(VNetScenarioTests), nameof(VNetScenarioTests.CreateShowListDeleteVirtualNetwork), "Network"),
        (typeof(VNetScenarioTests), nameof(VNetScenarioTests.PowerShellCmdlets_ConvertTheirParameters_AndRouteParameterSets), "Network"),
        (typeof(PublicIpLifecycleScenarioTests), nameof(PublicIpLifecycleScenarioTests.CreateShowListDeletePublicIpAddress), "Network"),
        (typeof(NetworkInterfaceLifecycleScenarioTests), nameof(NetworkInterfaceLifecycleScenarioTests.CreateShowListDeleteNetworkInterface), "Network"),
        (typeof(StorageAccountLifecycleScenarioTests), nameof(StorageAccountLifecycleScenarioTests.CreateShowListDeleteStorageAccount), "Storage"),
        // Shared Key authenticates these real data-plane requests, despite the stub ARM profile.
        (typeof(StorageDataPlaneLifecycleScenarioTests), nameof(StorageDataPlaneLifecycleScenarioTests.ContainerBlobLifecycle), "Storage"),
        (typeof(StorageDataPlaneLifecycleScenarioTests), nameof(StorageDataPlaneLifecycleScenarioTests.ShareDirectoryFileLifecycle), "Storage"),
    ];

    [Fact]
    public void ReviewedLiveMethods_HaveMethodLevelCategoryAndModuleTraits()
    {
        foreach (var (type, name, module) in s_reviewedLiveMethods)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            Assert.NotNull(method);
            Assert.True(IsTest(method), $"{type.Name}.{name} must be a Fact or Theory.");
            Assert.Equal("Live", Assert.Single(TraitValues(method.GetCustomAttributesData(), "Category")));
            Assert.Equal(module, Assert.Single(TraitValues(method.GetCustomAttributesData(), "Module")));
        }
    }

    [Fact]
    public void LiveSelection_ContainsExactlyTheReviewedMethods()
    {
        var expected = s_reviewedLiveMethods.Select(entry => $"{entry.Type.FullName}.{entry.Method}").Order(StringComparer.Ordinal).ToArray();
        var selected = TestMethods().Where(IsLive).Select(MethodId).Order(StringComparer.Ordinal).ToArray();

        Assert.NotEmpty(selected);
        Assert.Equal(expected, selected);
    }

    [Fact]
    public void LiveCategory_IsNeverAppliedToAnAssemblyClassOrNonTestHelper()
    {
        var assembly = typeof(LiveTestCatalogTests).Assembly;
        Assert.False(HasLiveCategory(assembly.GetCustomAttributesData()));
        foreach (var type in assembly.GetTypes())
        {
            Assert.False(HasLiveCategory(type.GetCustomAttributesData()), $"{type.FullName} must not mark its offline tests as live.");
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (HasLiveCategory(method.GetCustomAttributesData()))
                {
                    Assert.True(IsTest(method), $"{MethodId(method)} is a helper, not a selectable test.");
                }
            }
        }
    }

    [Fact]
    public void LiveSelection_ExcludesFakePlaybackAndFrameworkOnlyClasses()
    {
        Type[] offlineOnlyClasses =
        [
            // An OpenSession/UsesLiveServices branch can still be fake-backed.
            typeof(ManagementGroupDeploymentScenarioTests),
            // These fixed scripts deliberately skip Live: placeholder IDs and no cleanup.
            typeof(VmCreateScriptScenarioTests),
            typeof(VmCreateOrchestrationTests),
            typeof(ManagedServiceIdentityCmdletScenarioTests),
            typeof(KeyVaultSecretScenarioTests),
            typeof(KeyVaultCertificateScenarioTests),
            typeof(NetworkInterfaceScenarioTests),
            typeof(NetworkSecurityGroupScenarioTests),
            typeof(PublicIpScenarioTests),
            typeof(SubnetScenarioTests),
            typeof(GroupCreateParityTests),
            typeof(ScenarioHostTests),
            typeof(LiveModeTests),
            typeof(LiveTestCatalogTests),
            typeof(RecorderModeResolverTests),
            typeof(RecordingSanitizerTests),
            typeof(RecordingSessionTests),
            typeof(RecordPlaybackConcurrencyTests),
            typeof(RecordPlaybackTests),
            typeof(SessionRecordsTests),
            typeof(TestRunTests),
        ];

        foreach (var method in TestMethods().Where(method => offlineOnlyClasses.Contains(method.DeclaringType)))
        {
            Assert.False(IsLive(method), $"{MethodId(method)} must never count as a live pass.");
        }
    }

    private static IEnumerable<MethodInfo> TestMethods() => typeof(LiveTestCatalogTests).Assembly.GetTypes()
        .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(IsTest);

    // Theory and the script-specific attributes derive from FactAttribute. Metadata inspection
    // avoids their constructors, which may inspect ambient mode, the filesystem or installed shells.
    private static bool IsTest(MethodInfo method) => method.GetCustomAttributesData()
        .Any(attribute => typeof(FactAttribute).IsAssignableFrom(attribute.AttributeType));

    private static bool IsLive(MethodInfo method)
    {
        if (HasLiveCategory(method.GetCustomAttributesData()) || HasLiveCategory(method.Module.Assembly.GetCustomAttributesData()))
        {
            return true;
        }

        for (Type? type = method.DeclaringType; type is not null; type = type.BaseType)
        {
            if (HasLiveCategory(type.GetCustomAttributesData()))
            {
                return true;
            }
        }
        return false;
    }

    // VSTest filtering is case-insensitive: alternate casing must not hide an accidental live tag.
    private static bool HasLiveCategory(IEnumerable<CustomAttributeData> attributes) => TraitValues(attributes, "Category")
        .Any(value => string.Equals(value, "Live", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> TraitValues(IEnumerable<CustomAttributeData> attributes, string name) => attributes
        .Where(attribute => attribute.AttributeType == typeof(TraitAttribute)
            && attribute.ConstructorArguments.Count == 2
            && string.Equals(attribute.ConstructorArguments[0].Value as string, name, StringComparison.OrdinalIgnoreCase))
        .Select(attribute => (string)attribute.ConstructorArguments[1].Value!);

    private static string MethodId(MethodInfo method) => $"{method.DeclaringType!.FullName}.{method.Name}";
}