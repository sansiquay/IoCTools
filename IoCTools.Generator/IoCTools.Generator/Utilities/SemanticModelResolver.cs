namespace IoCTools.Generator.Utilities;

internal static class SemanticModelResolver
{
    /// <summary>
    ///     Returns a semantic model that can answer questions about <paramref name="syntaxReference" />.
    ///     A semantic model belongs to one syntax tree, and a type can be declared in more than one tree
    ///     (partial classes, a base class in another file). <paramref name="semanticModel" /> is returned
    ///     unchanged when it already belongs to the tree of the reference.
    /// </summary>
    internal static SemanticModel GetModelFor(SyntaxReference syntaxReference,
        SemanticModel semanticModel) =>
        syntaxReference.SyntaxTree == semanticModel.SyntaxTree
            ? semanticModel
            : semanticModel.Compilation.GetSemanticModel(syntaxReference.SyntaxTree);
}
