namespace CliniRdv.Domaine.Regles;

/// <summary>Petits libellés français partagés (journal d'audit).</summary>
public static class Libelles
{
    /// <summary>« 1ʳᵉ », « 2ᵉ », « 3ᵉ »… comme les entrées de démonstration du journal (« Adresse inconnue · 1ʳᵉ tentative »).</summary>
    public static string OrdinalFeminin(int rang) => rang == 1 ? "1ʳᵉ" : $"{rang}ᵉ";
}
