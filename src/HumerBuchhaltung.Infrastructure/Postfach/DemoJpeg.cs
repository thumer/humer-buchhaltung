namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// Demo mode only: writes a small baseline JPEG in greys, built from 8×8 blocks of one shade each. A block of one shade has
/// no detail, so every block is its mean (DC) value alone and the encoder needs no transform. The output depends on nothing
/// but the input.
/// </summary>
internal static class DemoJpeg
{
    /// <summary>The Huffman table for DC differences of ITU T.81, Annex K.3 (luminance).</summary>
    private static readonly byte[] DcLaengen = [0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>The AC table needs a single symbol: end of block (0x00), coded as one 0 bit.</summary>
    private static readonly byte[] AcLaengen = [1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>Every coefficient is quantised by 8, so a block's DC value is its shade minus 128.</summary>
    private const byte Quantisierung = 8;

    /// <param name="bloeckeBreit">Width in blocks of 8 pixels.</param>
    /// <param name="bloeckeHoch">Height in blocks of 8 pixels.</param>
    /// <param name="ton">The shade of the block in that column and row (0 black, 255 white).</param>
    public static byte[] Graustufen(int bloeckeBreit, int bloeckeHoch, Func<int, int, byte> ton)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bloeckeBreit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bloeckeHoch);
        ArgumentNullException.ThrowIfNull(ton);

        using var ausgabe = new MemoryStream();
        ausgabe.Write([0xFF, 0xD8]);

        // JFIF, version 1.1, no unit, aspect 1:1, no thumbnail.
        Segment(ausgabe, 0xE0, [(byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0]);
        Segment(ausgabe, 0xDB, [0x00, .. Enumerable.Repeat(Quantisierung, 64)]);
        var breite = bloeckeBreit * 8;
        var hoehe = bloeckeHoch * 8;
        Segment(ausgabe, 0xC0, [8, (byte)(hoehe >> 8), (byte)hoehe, (byte)(breite >> 8), (byte)breite, 1, 1, 0x11, 0]);
        Segment(ausgabe, 0xC4, [0x00, .. DcLaengen, .. Enumerable.Range(0, 12).Select(symbol => (byte)symbol)]);
        Segment(ausgabe, 0xC4, [0x10, .. AcLaengen, 0x00]);
        Segment(ausgabe, 0xDA, [1, 1, 0x00, 0, 63, 0]);

        var dc = Codes(DcLaengen);
        var bits = new Bitschreiber(ausgabe);
        var vorher = 0;
        for (var zeile = 0; zeile < bloeckeHoch; zeile++)
        {
            for (var spalte = 0; spalte < bloeckeBreit; spalte++)
            {
                var wert = ton(spalte, zeile) - 128;
                var unterschied = wert - vorher;
                vorher = wert;
                var groesse = Groesse(unterschied);
                var (code, laenge) = dc[groesse];
                bits.Schreiben(code, laenge);
                if (groesse > 0)
                {
                    bits.Schreiben(unterschied >= 0 ? unterschied : unterschied + (1 << groesse) - 1, groesse);
                }

                // End of block: every AC coefficient is zero.
                bits.Schreiben(0, 1);
            }
        }

        bits.Abschliessen();
        ausgabe.Write([0xFF, 0xD9]);
        return ausgabe.ToArray();
    }

    /// <summary>The category of a DC difference: how many bits its amount needs.</summary>
    private static int Groesse(int wert)
    {
        var betrag = Math.Abs(wert);
        var groesse = 0;
        while (betrag > 0)
        {
            groesse++;
            betrag >>= 1;
        }

        return groesse;
    }

    /// <summary>The canonical Huffman codes of a table whose symbols are 0, 1, 2 … in order.</summary>
    private static List<(int Code, int Laenge)> Codes(byte[] laengen)
    {
        var codes = new List<(int Code, int Laenge)>();
        var code = 0;
        for (var laenge = 1; laenge <= 16; laenge++)
        {
            for (var anzahl = 0; anzahl < laengen[laenge - 1]; anzahl++)
            {
                codes.Add((code, laenge));
                code++;
            }

            code <<= 1;
        }

        return codes;
    }

    private static void Segment(Stream ausgabe, byte marker, byte[] daten)
    {
        var laenge = daten.Length + 2;
        ausgabe.Write([0xFF, marker, (byte)(laenge >> 8), (byte)laenge]);
        ausgabe.Write(daten);
    }

    /// <summary>Writes bits from the highest on; a byte 0xFF in the data is followed by 0x00, as JPEG requires.</summary>
    private sealed class Bitschreiber(Stream ausgabe)
    {
        private int _puffer;
        private int _anzahl;

        public void Schreiben(int wert, int laenge)
        {
            for (var bit = laenge - 1; bit >= 0; bit--)
            {
                _puffer = (_puffer << 1) | ((wert >> bit) & 1);
                _anzahl++;
                if (_anzahl == 8)
                {
                    Byte();
                }
            }
        }

        /// <summary>Fills the last byte with ones.</summary>
        public void Abschliessen()
        {
            while (_anzahl != 0)
            {
                Schreiben(1, 1);
            }
        }

        private void Byte()
        {
            var wert = (byte)_puffer;
            ausgabe.WriteByte(wert);
            if (wert == 0xFF)
            {
                ausgabe.WriteByte(0x00);
            }

            _puffer = 0;
            _anzahl = 0;
        }
    }
}
