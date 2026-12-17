namespace Bitwarden.Server.Sdk.Resources.Caching.Tests;

/// <summary>
/// Cascade declarations that aren't true of the model, with the refusal each gets as the host starts.
/// </summary>
public sealed class UntrueCascadeDeclarations : TheoryData<Type, string>
{
    public UntrueCascadeDeclarations()
    {
        Add(new TheoryDataRow<Type, string>(
            typeof(ParentlessCopyQuery),
            "ParentlessCopyQuery declares CopyEntity.BranchId covered as ParentInvalidated, but it is not the key an included navigation names CopyEntity by: deleting its principal invalidates no entry these rows are read from.")
        { TestDisplayName = "ParentInvalidated on a key no include names" });
        Add(new TheoryDataRow<Type, string>(
            typeof(StrayCascadeCopyQuery),
            "StrayCascadeCopyQuery declares a cascade through CopyEntity.Title, which is no foreign key with a Cascade or SetNull "
            + "delete behaviour on a table its read is built from. Remove the declaration, or name the key the model has.")
        { TestDisplayName = "A cascade through a property that is no foreign key" });
    }
}
