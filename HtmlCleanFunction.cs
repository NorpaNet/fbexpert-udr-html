using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace FbExpert.Udr.Html;

/// <summary>
/// Fonction UDR <c>html_clean</c> : nettoie un BLOB texte HTML en flux, sans charger la
/// page entière en mémoire.
///
/// <para>Signature attendue (déclarée côté SQL) :</para>
/// <code>
/// HTML_CLEAN (
///     HTML             BLOB SUB_TYPE TEXT,  -- entrée
///     SUPPRESS_IMG     BOOLEAN DEFAULT FALSE,
///     SUPPRESS_LINK    BOOLEAN DEFAULT FALSE,
///     SUPPRESS_TABLE   BOOLEAN DEFAULT FALSE,
///     SUPPRESS_LIST    BOOLEAN DEFAULT FALSE,
///     SUPPRESS_HEADING BOOLEAN DEFAULT FALSE,
///     SOURCE_CHARSET   VARCHAR(31) DEFAULT 'UTF8',
///     TARGET_CHARSET   VARCHAR(31) DEFAULT 'UTF8',
///     TEXT_ONLY        BOOLEAN DEFAULT FALSE)
/// RETURNS BLOB SUB_TYPE TEXT
/// </code>
///
/// <para>
/// Le module demande le jeu <c>NONE</c> (octets bruts) : il décode lui-même avec
/// l'encodage source, alimente le sanitizer incrémental, puis réencode dans l'encodage
/// cible. Le nombre de paramètres est tolérant (1 à 8) pour accepter les déclarations
/// progressives des prototypes.
/// </para>
/// </summary>
internal sealed unsafe class HtmlCleanFunction : FunctionDefinition
{
    /// <summary>Position du BLOB HTML dans les paramètres d'entrée.</summary>
    private const int InputHtml = 0;

    /// <summary>Options booléennes (désactivées par défaut côté SQL).</summary>
    private const int InputSuppressImages = 1;
    private const int InputSuppressLinks = 2;
    private const int InputSuppressTables = 3;
    private const int InputSuppressLists = 4;
    private const int InputSuppressHeadings = 5;

    /// <summary>Jeux de caractères source et cible (noms Firebird).</summary>
    private const int InputSourceCharset = 6;
    private const int InputTargetCharset = 7;

    /// <summary>Sortie texte brut : balises retirées, entités décodées, blancs normalisés.</summary>
    private const int InputTextOnly = 8;

    /// <summary>Position du BLOB de sortie.</summary>
    private const int OutputHtml = 0;

    /// <summary>Bornes de tolérance sur la signature (prototypes partiels).</summary>
    private const int MinimumInputs = 1;
    private const int MaximumInputs = 9;
    private const int ExpectedOutputs = 1;

    /// <summary>
    /// Seuil de vidage du tampon de sortie : on n'attend pas un segment complet pour
    /// écrire, afin de borner la mémoire quand la page produit beaucoup de petits
    /// fragments.
    /// </summary>
    private const int OutputFlushThreshold = FirebirdUdrAbi.SegmentSize / 2;

    public HtmlCleanFunction() : base(FirebirdUdrAbi.HtmlCleanEntryPoint)
    {
    }

    /// <summary>Vérifie que l'entrée et la sortie sont bien des BLOB texte.</summary>
    protected override void Validate(IntPtr input, IntPtr output, IntPtr status)
    {
        if (InCount < MinimumInputs || InCount > MaximumInputs || OutCount != ExpectedOutputs)
        {
            UdrPlugin.SetError(
                status,
                "html_clean attend un BLOB texte, 6 options booléennes et 2 charsets optionnels.");
            return;
        }

        if (UdrPlugin.GetUInt(input, status, FirebirdUdrAbi.MetadataGetType, 0)
                != FirebirdUdrAbi.SqlBlob
            || UdrPlugin.GetUInt(output, status, FirebirdUdrAbi.MetadataGetType, 0)
                != FirebirdUdrAbi.SqlBlob
            || UdrPlugin.GetInt(input, status, FirebirdUdrAbi.MetadataGetSubType, 0)
                != FirebirdUdrAbi.BlobSubTypeText
            || UdrPlugin.GetInt(output, status, FirebirdUdrAbi.MetadataGetSubType, 0)
                != FirebirdUdrAbi.BlobSubTypeText)
        {
            UdrPlugin.SetError(status, "html_clean : les paramètres doivent être des BLOB texte.");
        }
    }

    /// <summary>
    /// Lit le BLOB d'entrée segment par segment, nettoie en flux et écrit le BLOB de
    /// sortie. Toute erreur est publiée dans le vecteur d'état ; les BLOB sont annulés
    /// et les interfaces libérées dans tous les cas.
    /// </summary>
    public override void Execute(IntPtr status, IntPtr context, IntPtr inMsg, IntPtr outMsg)
    {
        var outNull = outMsg + OutNull(OutputHtml);
        Marshal.WriteInt16(outNull, FirebirdUdrAbi.Null);

        if (Marshal.ReadInt16(inMsg + InNull(InputHtml)) != FirebirdUdrAbi.NotNull)
        {
            return;
        }

        IntPtr attachment = 0;
        IntPtr transaction = 0;
        IntPtr inputBlob = 0;
        IntPtr outputBlob = 0;
        var buffer = Marshal.AllocHGlobal(FirebirdUdrAbi.SegmentSize);

        try
        {
            attachment = GetContextInterface(context, status, FirebirdUdrAbi.ContextGetAttachment);
            transaction = GetContextInterface(context, status, FirebirdUdrAbi.ContextGetTransaction);

            if (attachment == 0 || transaction == 0 || UdrPlugin.HasErrors(status))
            {
                return;
            }

            inputBlob = OpenBlob(attachment, transaction, inMsg + InOffset(InputHtml), status);

            if (inputBlob == 0 || UdrPlugin.HasErrors(status))
            {
                return;
            }

            outputBlob = CreateBlob(attachment, transaction, outMsg + OutOffset(OutputHtml), status);

            if (outputBlob == 0 || UdrPlugin.HasErrors(status))
            {
                return;
            }

            var options = new HtmlSanitizeOptions(
                SuppressImages: ReadBool(inMsg, InputSuppressImages),
                SuppressLinks: ReadBool(inMsg, InputSuppressLinks),
                SuppressTables: ReadBool(inMsg, InputSuppressTables),
                SuppressLists: ReadBool(inMsg, InputSuppressLists),
                SuppressHeadings: ReadBool(inMsg, InputSuppressHeadings),
                TextOnly: ReadBool(inMsg, InputTextOnly));

            var sourceName = ReadString(inMsg, InputSourceCharset);
            var targetName = ReadString(inMsg, InputTargetCharset);

            if (string.IsNullOrWhiteSpace(sourceName))
            {
                sourceName = FirebirdUdrAbi.DefaultCharset;
            }

            if (string.IsNullOrWhiteSpace(targetName))
            {
                targetName = sourceName;
            }

            var sourceEncoding = CharsetResolver.Resolve(sourceName);
            var targetEncoding = CharsetResolver.Resolve(targetName);

            var sink = new BlobTextSink(outputBlob, status, buffer, targetEncoding);

            if (options.TextOnly)
            {
                // Le texte brut demande une conversion globale (entités, blancs) : on
                // met le HTML nettoyé de côté, puis on écrit le texte.
                var cleaned = new System.Text.StringBuilder();
                var buffered = new HtmlStreamSanitizer(options, text => cleaned.Append(text));

                ReadBlob(inputBlob, status, buffer, buffered, sourceEncoding);

                if (UdrPlugin.HasErrors(status))
                {
                    return;
                }

                buffered.Flush();
                sink.Write(HtmlSanitizer.ToPlainText(cleaned.ToString()));
                sink.Flush();
                CloseBlob(ref outputBlob, status);
                Marshal.WriteInt16(outNull, FirebirdUdrAbi.NotNull);
                return;
            }

            var sanitizer = new HtmlStreamSanitizer(options, sink.Write);

            ReadBlob(inputBlob, status, buffer, sanitizer, sourceEncoding);

            if (UdrPlugin.HasErrors(status))
            {
                return;
            }

            sanitizer.Flush();
            sink.Flush();
            CloseBlob(ref outputBlob, status);
            Marshal.WriteInt16(outNull, FirebirdUdrAbi.NotNull);
        }
        catch (Exception ex)
        {
            UdrPlugin.SetError(status, ex.Message);
        }
        finally
        {
            if (outputBlob != 0)
            {
                CancelBlob(ref outputBlob, status);
            }

            if (inputBlob != 0)
            {
                CancelBlob(ref inputBlob, status);
            }

            UdrPlugin.Release(transaction);
            UdrPlugin.Release(attachment);
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Lit un booléen (1 octet) ; NULL ou absent vaut <c>false</c>.</summary>
    private bool ReadBool(IntPtr message, int index)
    {
        if (index >= InCount)
        {
            return false;
        }

        if (Marshal.ReadInt16(message + InNull(index)) != FirebirdUdrAbi.NotNull)
        {
            return false;
        }

        return Marshal.ReadByte(message + InOffset(index)) != 0;
    }

    /// <summary>
    /// Lit un paramètre VARCHAR : préfixe de longueur sur 2 octets (little-endian), puis
    /// les octets UTF-8. La longueur est bornée par la longueur déclarée du champ.
    /// </summary>
    private string ReadString(IntPtr message, int index)
    {
        if (index >= InCount
            || Marshal.ReadInt16(message + InNull(index)) != FirebirdUdrAbi.NotNull)
        {
            return string.Empty;
        }

        var offset = InOffset(index);
        var maxLength = InLength(index) - FirebirdUdrAbi.VarcharLengthPrefix;

        if (maxLength <= 0)
        {
            return string.Empty;
        }

        var length = (int)(ushort)Marshal.ReadInt16(message + offset);

        if (length > maxLength)
        {
            length = maxLength;
        }

        if (length == 0)
        {
            return string.Empty;
        }

        var bytes = new byte[length];
        Marshal.Copy(message + offset + FirebirdUdrAbi.VarcharLengthPrefix, bytes, 0, length);
        return Encoding.UTF8.GetString(bytes).Trim();
    }

    /// <summary>
    /// Lit le BLOB segment par segment, décode avec l'encodage source (un caractère
    /// multi-octets peut chevaucher deux segments : le <see cref="Decoder"/> conserve
    /// l'état) et alimente le sanitizer incrémental.
    /// </summary>
    private static void ReadBlob(
        IntPtr blob,
        IntPtr status,
        IntPtr buffer,
        HtmlStreamSanitizer sanitizer,
        Encoding sourceEncoding)
    {
        var decoder = sourceEncoding.GetDecoder();
        var segment = new byte[FirebirdUdrAbi.SegmentSize];
        var chars = new char[FirebirdUdrAbi.SegmentSize];
        var getSegment = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, void*, uint*, int>)
            UdrPlugin.Method(blob, FirebirdUdrAbi.BlobGetSegment);

        while (true)
        {
            uint length = 0;
            var result = getSegment(
                blob, status, FirebirdUdrAbi.SegmentSize, (void*)buffer, &length);

            if (UdrPlugin.HasErrors(status))
            {
                return;
            }

            // RESULT_OK (0) et RESULT_SEGMENT (2) portent des données ; RESULT_NO_DATA
            // (1) termine le BLOB.
            if (result is FirebirdUdrAbi.BlobResultOk or FirebirdUdrAbi.BlobResultSegment)
            {
                if (length == 0)
                {
                    continue;
                }

                Marshal.Copy(buffer, segment, 0, (int)length);
                var count = decoder.GetChars(segment, 0, (int)length, chars, 0, flush: false);

                if (count > 0)
                {
                    sanitizer.Write(chars.AsSpan(0, count));
                }

                continue;
            }

            break;
        }

        // Termine le décodeur : un caractère partiel en fin de flux est signalé ici.
        var tail = decoder.GetChars(Array.Empty<byte>(), 0, 0, chars, 0, flush: true);

        if (tail > 0)
        {
            sanitizer.Write(chars.AsSpan(0, tail));
        }
    }

    /// <summary>Récupère une interface du contexte (attachment ou transaction).</summary>
    private static IntPtr GetContextInterface(IntPtr context, IntPtr status, int slot)
    {
        var call = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)UdrPlugin.Method(
            context,
            slot);
        return call(context, status);
    }

    /// <summary>Ouvre le BLOB d'entrée identifié par le message (identifiant BLOB).</summary>
    private static IntPtr OpenBlob(IntPtr attachment, IntPtr transaction, IntPtr id, IntPtr status)
    {
        var openBlob = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, uint, byte*, IntPtr>)
            UdrPlugin.Method(attachment, FirebirdUdrAbi.AttachmentOpenBlob);
        return openBlob(attachment, status, transaction, id, 0, null);
    }

    /// <summary>Crée le BLOB de sortie (écriture).</summary>
    private static IntPtr CreateBlob(IntPtr attachment, IntPtr transaction, IntPtr id, IntPtr status)
    {
        var createBlob = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, uint, byte*, IntPtr>)
            UdrPlugin.Method(attachment, FirebirdUdrAbi.AttachmentCreateBlob);
        return createBlob(attachment, status, transaction, id, 0, null);
    }

    /// <summary>Valide le BLOB de sortie (équivalent d'un commit d'écriture).</summary>
    private static void CloseBlob(ref IntPtr blob, IntPtr status)
    {
        if (blob == 0)
        {
            return;
        }

        var close = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)UdrPlugin.Method(
            blob,
            FirebirdUdrAbi.BlobClose);
        close(blob, status);
        blob = 0;
    }

    /// <summary>Annule un BLOB (entrée non lue jusqu'au bout ou sortie en échec).</summary>
    private static void CancelBlob(ref IntPtr blob, IntPtr status)
    {
        if (blob == 0)
        {
            return;
        }

        var cancel = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)UdrPlugin.Method(
            blob,
            FirebirdUdrAbi.BlobCancel);
        cancel(blob, status);
        blob = 0;
    }

    /// <summary>
    /// Écrit les fragments nettoyés dans le BLOB de sortie, par segments de 32 Ko, avec
    /// l'encodage cible. Le tampon de texte est vidé dès qu'il atteint la moitié d'un
    /// segment pour borner la mémoire.
    /// </summary>
    private sealed class BlobTextSink
    {
        private readonly IntPtr _blob;
        private readonly IntPtr _status;
        private readonly IntPtr _buffer;
        private readonly Encoding _encoding;
        private readonly StringBuilder _text = new();

        public BlobTextSink(IntPtr blob, IntPtr status, IntPtr buffer, Encoding encoding)
        {
            _blob = blob;
            _status = status;
            _buffer = buffer;
            _encoding = encoding;
        }

        /// <summary>Accumule un fragment de texte nettoyé et vide le tampon si nécessaire.</summary>
        public void Write(string text)
        {
            if (text.Length == 0)
            {
                return;
            }

            _text.Append(text);

            if (_text.Length >= OutputFlushThreshold)
            {
                Flush();
            }
        }

        /// <summary>Encode le tampon et l'écrit en segments ; toute erreur est publiée.</summary>
        public void Flush()
        {
            if (_text.Length == 0)
            {
                return;
            }

            var bytes = _encoding.GetBytes(_text.ToString());
            _text.Clear();

            var putSegment = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, void*, void>)
                UdrPlugin.Method(_blob, FirebirdUdrAbi.BlobPutSegment);

            for (var offset = 0; offset < bytes.Length; offset += FirebirdUdrAbi.SegmentSize)
            {
                var length = Math.Min(FirebirdUdrAbi.SegmentSize, bytes.Length - offset);
                Marshal.Copy(bytes, offset, _buffer, length);
                putSegment(_blob, _status, (uint)length, (void*)_buffer);

                if (UdrPlugin.HasErrors(_status))
                {
                    throw new InvalidOperationException(
                        "Écriture du BLOB de sortie impossible.");
                }
            }
        }
    }
}
