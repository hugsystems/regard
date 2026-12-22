namespace Regard.Core.Demo;

/// <summary>
/// Proper names of the fictional demo people and places (German first and last names, towns with ZIP codes and dialling codes, street names).
/// Names are not translated; this file is the one place in the demo generator where non-English words are allowed.
/// </summary>
internal static class DemoNames
{
    internal static readonly (string Zip, string City, string Area)[] Cities =
    {
        ("78713", "Schramberg", "07422"), ("78628", "Rottweil", "0741"), ("78050", "Villingen-Schwenningen", "07721"),
        ("77652", "Offenburg", "0781"), ("77933", "Lahr", "07821"), ("77704", "Oberkirch", "07802"),
        ("77723", "Gengenbach", "07803"), ("77767", "Appenweier", "07805"), ("77749", "Hohberg", "07808"),
        ("77694", "Kehl", "07851"), ("77855", "Achern", "07841"), ("77815", "Bühl", "07223"),
        ("79098", "Freiburg", "0761"), ("72764", "Reutlingen", "07121"), ("72072", "Tübingen", "07071"),
        ("70173", "Stuttgart", "0711"), ("71034", "Böblingen", "07031"), ("73728", "Esslingen", "0711"),
        ("73430", "Aalen", "07361"), ("89073", "Ulm", "0731"), ("88212", "Ravensburg", "0751"),
        ("88045", "Friedrichshafen", "07541"), ("78462", "Konstanz", "07531"), ("78532", "Tuttlingen", "07461"),
        ("78647", "Trossingen", "07425"), ("76133", "Karlsruhe", "0721"), ("74072", "Heilbronn", "07131"),
        ("72336", "Balingen", "07433"), ("72160", "Horb am Neckar", "07451"), ("90402", "Nürnberg", "0911"),
        ("80331", "München", "089"), ("86150", "Augsburg", "0821"), ("93047", "Regensburg", "0941"),
        ("97070", "Würzburg", "0931"), ("72458", "Albstadt", "07431"), ("88400", "Biberach an der Riß", "07351"),
    };

    internal static readonly string[] FirstNamesM = { "Hans", "Jörg", "Markus", "Thomas", "Stefan", "Michael", "Andreas", "Frank", "Peter", "Konrad", "Uwe", "Jürgen", "Martin", "Rainer", "Tobias", "Matthias", "Christian", "Bernd", "Dieter", "Florian" };
    internal static readonly string[] FirstNamesF = { "Anna", "Petra", "Sabine", "Monika", "Claudia", "Katrin", "Susanne", "Birgit", "Andrea", "Heike", "Julia", "Nicole", "Martina", "Silke", "Ute", "Carina", "Verena", "Daniela" };
    internal static readonly string[] LastNames =
    {
        "Müller", "Schmid", "Schneider", "Fischer", "Weber", "Meyer", "Wagner", "Becker", "Schulz", "Hoffmann", "Schäfer", "Koch",
        "Bauer", "Richter", "Klein", "Wolf", "Schröder", "Neumann", "Schwarz", "Zimmermann", "Braun", "Krüger", "Hofmann", "Hartmann",
        "Lange", "Schmitt", "Werner", "Krause", "Meier", "Lehmann", "Köhler", "Herrmann", "König", "Walter", "Mayer", "Huber",
        "Kaiser", "Fuchs", "Peters", "Lang", "Scholz", "Möller", "Weiß", "Jung", "Hahn", "Schubert", "Vogel", "Friedrich", "Keller", "Günther",
    };

    internal static readonly string[] Streets = { "Brunnenweg", "Gewerbestraße", "Am Mühlbach", "Industrieweg", "Talstraße", "Werkstraße", "Schlossbergweg", "Bahnhofsweg", "Lindenallee", "Im Gewerbepark", "Mühlenweg", "Hammerschmiedeweg" };
}
