namespace FbExpert.Udr.Html;

/// <summary>
/// Constantes de l'ABI Firebird utilisée par le module UDR (interface CLoop).
///
/// <para>
/// Firebird n'expose pas d'en-tête C# : le module reconstruit les vtables à la main,
/// exactement comme <c>src/FbExpert.Infrastructure/Import/FirebirdOoApi.cs</c>. Chaque
/// nombre ci-dessous est un <b>indice de méthode</b> dans la vtable de l'interface
/// correspondante (fichier Firebird <c>include/firebird/IdlFbInterfaces.h</c>) ou une
/// constante du vecteur d'état (<c>iberror.h</c>). Les valeurs sont figées par l'ABI :
/// les modifier casse le module.
/// </para>
///
/// <para>
/// Disposition d'un objet CLoop : <c>[référence] [vtable] [données spécifiques]</c>.
/// Une vtable commence par deux entrées (<c>dummy</c>, <c>version</c>) ; les méthodes
/// suivent à partir de l'indice 2. C'est pourquoi <see cref="VtableFirstMethod"/> vaut 2
/// et pourquoi l'identifiant d'objet est lu à <see cref="ObjectIdOffset"/>.
/// </para>
/// </summary>
internal static class FirebirdUdrAbi
{
    // ---------------------------------------------------------------------
    // Point d'entrée et noms d'objets
    // ---------------------------------------------------------------------

    /// <summary>Symbole exporté que Firebird appelle pour charger le module.</summary>
    public const string PluginEntryPoint = "firebird_udr_plugin";

    /// <summary>Fonction de test ABI : somme de trois entiers.</summary>
    public const string SumArgsEntryPoint = "sum_args";

    /// <summary>Fonction de nettoyage HTML (BLOB texte en entrée et en sortie).</summary>
    public const string HtmlCleanEntryPoint = "html_clean";

    // ---------------------------------------------------------------------
    // Versions des interfaces (2e entrée de la vtable)
    // ---------------------------------------------------------------------

    /// <summary>Version de l'interface <c>IUdrFunctionFactory</c> attendue par Firebird 5/6.</summary>
    public const int FactoryVersion = 3;

    /// <summary>Version de l'interface <c>IExternalFunction</c> attendue par Firebird 5/6.</summary>
    public const int FunctionVersion = 3;

    // ---------------------------------------------------------------------
    // Disposition mémoire des objets et vtables
    // ---------------------------------------------------------------------

    /// <summary>Indice de la première méthode dans une vtable (après <c>dummy</c> et <c>version</c>).</summary>
    public const int VtableFirstMethod = 2;

    /// <summary>Nombre d'entrées de la vtable avant les méthodes.</summary>
    public const int VtableHeaderEntries = 2;

    /// <summary>Décalage de l'identifiant d'objet : après deux pointeurs (référence + vtable).</summary>
    public static int ObjectIdOffset => 2 * IntPtr.Size;

    /// <summary>Taille allouée pour un objet CLoop : deux pointeurs + l'identifiant (int).</summary>
    public static int ObjectSize => 3 * IntPtr.Size;

    /// <summary>Taille d'un indicateur de NULL dans un message (SMALLINT).</summary>
    public const int NullIndicatorSize = 2;

    // ---------------------------------------------------------------------
    // IUdrPlugin (enregistrement des fonctions)
    // ---------------------------------------------------------------------

    /// <summary><c>IUdrPlugin::registerFunction</c>.</summary>
    public const int UdrPluginRegisterFunction = 3;

    // ---------------------------------------------------------------------
    // IStatus (vecteur d'état)
    // ---------------------------------------------------------------------

    /// <summary><c>IStatus::getState</c>.</summary>
    public const int StatusGetState = 4;

    /// <summary><c>IStatus::setErrors</c>.</summary>
    public const int StatusSetErrors = 5;

    /// <summary>Bit « erreur » renvoyé par <c>IStatus::getState</c>.</summary>
    public const int StatusErrorFlag = 0x2;

    /// <summary><c>isc_arg_gds</c> : premier élément d'un vecteur d'état.</summary>
    public const int IscArgGds = 1;

    /// <summary><c>isc_arg_string</c> : élément « chaîne » du vecteur d'état.</summary>
    public const int IscArgString = 2;

    /// <summary><c>isc_arg_end</c> : termine le vecteur d'état.</summary>
    public const int IscArgEnd = 0;

    /// <summary><c>isc_random</c> : code GDS générique « message libre ».</summary>
    public const int IscRandom = 335544382;

    /// <summary>Nombre d'éléments écrits dans le vecteur (gds, code, string, texte, fin).</summary>
    public const int StatusVectorEntries = 5;

    // ---------------------------------------------------------------------
    // IExternalContext (contexte d'exécution)
    // ---------------------------------------------------------------------

    /// <summary><c>IExternalContext::getAttachment</c>.</summary>
    public const int ContextGetAttachment = 4;

    /// <summary><c>IExternalContext::getTransaction</c>.</summary>
    public const int ContextGetTransaction = 5;

    // ---------------------------------------------------------------------
    // IMessageMetadata (offsets, NULL, longueurs, types)
    // ---------------------------------------------------------------------

    /// <summary><c>IMessageMetadata::getCount</c>.</summary>
    public const int MetadataGetCount = 4;

    /// <summary><c>IMessageMetadata::getType</c> (code de type SQL).</summary>
    public const int MetadataGetType = 9;

    /// <summary><c>IMessageMetadata::getSubType</c> (sous-type BLOB).</summary>
    public const int MetadataGetSubType = 11;

    /// <summary><c>IMessageMetadata::getLength</c> (longueur du champ en octets).</summary>
    public const int MetadataGetLength = 12;

    /// <summary><c>IMessageMetadata::getOffset</c> (décalage de la valeur dans le message).</summary>
    public const int MetadataGetOffset = 15;

    /// <summary><c>IMessageMetadata::getNullOffset</c> (décalage de l'indicateur de NULL).</summary>
    public const int MetadataGetNullOffset = 16;

    /// <summary><c>IMetadataBuilder::getMessageMetadata</c> (métadonnées d'entrée).</summary>
    public const int MetadataBuilderGetInput = 6;

    /// <summary><c>IMetadataBuilder::getMessageMetadata</c> (métadonnées de sortie).</summary>
    public const int MetadataBuilderGetOutput = 7;

    /// <summary>Nombre maximal de paramètres suivis par <see cref="FunctionDefinition"/>.</summary>
    public const int MaxParameters = 16;

    // ---------------------------------------------------------------------
    // Types SQL et BLOB
    // ---------------------------------------------------------------------

    /// <summary><c>SQL_BLOB</c> (code de type dans les métadonnées).</summary>
    public const uint SqlBlob = 520;

    /// <summary><c>SQL_TEXT</c> pour <c>BLOB SUB_TYPE TEXT</c>.</summary>
    public const int BlobSubTypeText = 1;

    /// <summary>Taille par défaut d'un segment BLOB (32 Ko).</summary>
    public const int SegmentSize = 32768;

    /// <summary><c>IBlob::getSegment</c>.</summary>
    public const int BlobGetSegment = 5;

    /// <summary><c>IBlob::putSegment</c>.</summary>
    public const int BlobPutSegment = 6;

    /// <summary><c>IBlob::cancel</c> (libère un BLOB non abouti).</summary>
    public const int BlobCancel = 10;

    /// <summary><c>IBlob::close</c> (valide l'écriture).</summary>
    public const int BlobClose = 11;

    /// <summary><c>IReferenceCounted::release</c> (commun à toutes les interfaces).</summary>
    public const int ReferenceRelease = 3;

    /// <summary><c>IAttachment::createBlob</c>.</summary>
    public const int AttachmentCreateBlob = 9;

    /// <summary><c>IAttachment::openBlob</c>.</summary>
    public const int AttachmentOpenBlob = 10;

    /// <summary><c>getSegment</c> : segment lu.</summary>
    public const int BlobResultOk = 0;

    /// <summary><c>getSegment</c> : plus de données.</summary>
    public const int BlobResultNoData = 1;

    /// <summary><c>getSegment</c> : segment partiel (continue).</summary>
    public const int BlobResultSegment = 2;

    // ---------------------------------------------------------------------
    // Représentation des messages
    // ---------------------------------------------------------------------

    /// <summary>Valeur de l'indicateur de NULL pour une valeur présente.</summary>
    public const short NotNull = 0;

    /// <summary>Valeur de l'indicateur de NULL pour une valeur absente.</summary>
    public const short Null = 1;

    /// <summary>Préfixe de longueur d'un VARCHAR dans un message PSQL (2 octets).</summary>
    public const int VarcharLengthPrefix = 2;

    // ---------------------------------------------------------------------
    // Jeux de caractères
    // ---------------------------------------------------------------------

    /// <summary>
    /// Nom de jeu demandé à Firebird : <c>NONE</c> signifie « octets bruts », que le
    /// module décode lui-même selon <c>SOURCE_CHARSET</c>/<c>TARGET_CHARSET</c>.
    /// </summary>
    public const string RawCharsetName = "NONE";

    /// <summary>Jeu par défaut des paramètres de charset de <c>html_clean</c>.</summary>
    public const string DefaultCharset = "UTF8";
}
