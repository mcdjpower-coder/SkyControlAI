using SkyControl;

internal static class TourCatalog
{
    public static IReadOnlyList<FlightTour> All { get; } =
    [
        new("Berlin · Wasser und Fluggeschichte", "EDDB",
        [
            new("Großer Müggelsee", 52.437, 13.651, 1.3,
                "Der große Müggelsee ist Berlins größter See. Im Norden liegt das historische Wasserwerk am Ufer. Von oben erkennt man gut, wie weit der Stadtwald im Berliner Südosten bis ans Wasser reicht."),
            new("Treptower Park", 52.487, 13.470, 1.0,
                "Der Treptower Park folgt dem Ufer der Spree. Auf Höhe des Parks liegt die Insel der Jugend, die vom Land aus über eine Brücke erreichbar ist. Die breiten Uferbereiche unterscheiden sich deutlich von den dichter bebauten Stadtteilen weiter westlich."),
            new("Tempelhofer Feld", 52.474, 13.403, 1.0,
                "Unter uns liegt das frühere Flugfeld von Tempelhof. Die parallelen Bahnen machen den Platz aus der Luft leicht erkennbar. Heute nutzen Berlinerinnen und Berliner das Gelände unter anderem zum Radfahren, Skaten und Drachensteigen.")
        ]),
        new("Hamburg · Hafen und Alster", "EDDH",
        [
            new("Außenalster", 53.568, 10.010, 1.0,
                "Die Außenalster öffnet sich mitten in der Stadt zu einer großen Wasserfläche. Im Süden liegt die kleinere Binnenalster. Zwischen beiden queren Brücken den schmalen Übergang."),
            new("Speicherstadt", 53.544, 9.996, 0.7,
                "Die Speicherstadt entstand als Lagerhausviertel am Hafen. Die roten Backsteinbauten stehen auf schmalen Inseln zwischen Fleeten. Aus der Luft lässt sich gut erkennen, wie eng Wasserwege und Lagerhäuser zusammenliegen."),
            new("Elbphilharmonie", 53.541, 9.984, 0.6,
                "An der Spitze des Kais endet die HafenCity mit der Elbphilharmonie. Der gläserne Konzertbau ruht auf einem ehemaligen Speicher. Das gewellte Dach hebt sich vom geradlinigen Kai ab.")
        ])
    ];
}

