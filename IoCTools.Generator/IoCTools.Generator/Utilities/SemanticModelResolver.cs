namespace IoCTools.Generator.Utilities;

internal static class SemanticModelResolver
{
    /// <summary>
    ///     Returns a semantic model that can answer questions about <paramref name="syntaxReference" />.
    ///     A semantic model belongs to one syntax tree, and a type can be declared in more than one tree
    ///     (partial classes, a base class in another file). <paramref name="semanticModel" /> is returned
    ///     unchanged when it already belongs to the tree of the reference, and also when the tree is not
    ///     part of the compilation (a type of a referenced project): the compilation has no model for it.
    /// </summary>
    internal static SemanticModel GetModelFor(SyntaxReference syntaxReference,
        SemanticModel semanticModel)
    {
        var syntaxTree = syntaxReference.SyntaxTree;
        if (syntaxTree == semanticModel.SyntaxTree) return semanticModel;

        return semanticModel.Compilation.ContainsSyntaxTree(syntaxTree)
            ? semanticModel.Compilation.GetSemanticModel(syntaxTree)
            : semanticModel;
    }
}
