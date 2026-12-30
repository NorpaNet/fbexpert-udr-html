using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace FbExpert.Udr.Html;

/// <summary>
/// Hôte UDR NativeAOT construit directement sur l'ABI CLoop de Firebird.
///
/// <para>
/// Le module exporte <see cref="FirebirdUdrAbi.PluginEntryPoint"/>, qui enregistre deux
/// fonctions auprès de Firebird :
/// <list type="bullet">
/// <item><c>sum_args</c> : test de fumée de l'ABI (somme d'entiers) ;</item>
/// <item><c>html_clean</c> : nettoyage HTML d'un BLOB texte (voir
/// <see cref="HtmlCleanFunction"/>).</item>
/// </list>
/// </para>
///
/// <para>
/// Cycle de vie : Firebird appelle une fois <c>firebird_udr_plugin</c> (enregistrement),
/// puis <c>setup</c> une fois par fonction déclarée, puis <c>execute</c> à chaque ligne.
/// Les objets CLoop (usine, fonction) sont alloués une seule fois et réutilisés ; le
/// module ne rend pas la main à Firebird avant l'arrêt du processus.
/// </para>
///
/// <para>
/// Toutes les constantes d'ABI (indices de vtable, codes du vecteur d'état, types SQL)
/// sont centralisées dans <see cref="FirebirdUdrAbi"/> : ne jamais écrire un indice
/// « en dur » ici.
/// </para>
/// </summary>
public static unsafe class UdrPlugin
{
    private static readonly IntPtr FactoryVtable;
    private static readonly IntPtr FunctionVtable;
    private static readonly IntPtr UnloadFlag;
    private static readonly FunctionDefinition[] Functions;
    private static readonly IntPtr[] FactoryObjects;
    private static readonly IntPtr[] FunctionObjects;

    static UdrPlugin()
    {
        // Firebird attend un pointeur vers un drapeau « décharger le module ».
        UnloadFlag = Marshal.AllocHGlobal(1);

        Functions =
        [
            new SumArgsFunction(),
            new HtmlCleanFunction()
        ];

        // Vtable d'usine : dispose, setup, newItem (l'ordre est imposé par l'IDL).
        FactoryVtable = CreateVtable(
            FirebirdUdrAbi.FactoryVersion,
            (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&FactoryDispose,
            (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&FactorySetup,
            (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr>)&FactoryNewItem);

        // Vtable de fonction : dispose, getCharSet, execute.
        FunctionVtable = CreateVtable(
            FirebirdUdrAbi.FunctionVersion,
            (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&FunctionDispose,
            (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, byte*, uint, void>)&FunctionGetCharSet,
            (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&FunctionExecute);

        FactoryObjects = new IntPtr[Functions.Length];
        FunctionObjects = new IntPtr[Functions.Length];

        for (var i = 0; i < Functions.Length; i++)
        {
            FactoryObjects[i] = CreateObject(FactoryVtable, i);
            FunctionObjects[i] = CreateObject(FunctionVtable, i);
        }
    }

    /// <summary>Point d'entrée natif appelé par Firebird pour charger le module.</summary>
    [UnmanagedCallersOnly(
        EntryPoint = FirebirdUdrAbi.PluginEntryPoint,
        CallConvs = new[] { typeof(CallConvCdecl) })]
    public static IntPtr FirebirdUdrPlugin(IntPtr status, IntPtr unloadFlag, IntPtr udrPlugin)
    {
        try
        {
            Register(udrPlugin, status, Functions[0].EntryPoint, FactoryObjects[0]);
            Register(udrPlugin, status, Functions[1].EntryPoint, FactoryObjects[1]);
        }
        catch (Exception ex)
        {
            SetError(status, ex.Message);
        }

        return UnloadFlag;
    }

    /// <summary>Enregistre une fonction : nom ASCII terminé par zéro + usine associée.</summary>
    private static void Register(IntPtr udrPlugin, IntPtr status, string entryPoint, IntPtr factory)
    {
        var bytes = Encoding.ASCII.GetBytes(entryPoint + "\0");
        var name = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, name, bytes.Length);

        try
        {
            var register = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte*, IntPtr, void>)
                Method(udrPlugin, FirebirdUdrAbi.UdrPluginRegisterFunction);
            register(udrPlugin, status, (byte*)name, factory);
        }
        finally
        {
            Marshal.FreeHGlobal(name);
        }
    }

    /// <summary>Libération de l'usine : rien à faire, les objets vivent jusqu'à l'arrêt.</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void FactoryDispose(IntPtr self)
    {
    }

    /// <summary>Prépare une fonction : lit les métadonnées d'entrée/sortie une seule fois.</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void FactorySetup(
        IntPtr self,
        IntPtr status,
        IntPtr context,
        IntPtr metadata,
        IntPtr inBuilder,
        IntPtr outBuilder)
    {
        try
        {
            var definition = Functions[GetId(self)];
            definition.Setup(status, metadata);
        }
        catch (Exception ex)
        {
            SetError(status, ex.Message);
        }
    }

    /// <summary>Crée l'instance de fonction associée à l'usine (une par fonction déclarée).</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr FactoryNewItem(IntPtr self, IntPtr status, IntPtr context, IntPtr metadata)
    {
        try
        {
            return FunctionObjects[GetId(self)];
        }
        catch (Exception ex)
        {
            SetError(status, ex.Message);
            return 0;
        }
    }

    /// <summary>Libération de la fonction : rien à faire.</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void FunctionDispose(IntPtr self)
    {
    }

    /// <summary>
    /// Déclare le jeu de caractères demandé. <c>NONE</c> = octets bruts : le module
    /// décode lui-même selon les paramètres <c>SOURCE_CHARSET</c>/<c>TARGET_CHARSET</c>.
    /// </summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void FunctionGetCharSet(
        IntPtr self,
        IntPtr status,
        IntPtr context,
        byte* name,
        uint nameSize)
    {
        if (name == null || nameSize < 5)
        {
            return;
        }

        name[0] = (byte)'N';
        name[1] = (byte)'O';
        name[2] = (byte)'N';
        name[3] = (byte)'E';
        name[4] = 0;
    }

    /// <summary>Exécute la fonction pour la ligne courante (un appel par ligne).</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void FunctionExecute(
        IntPtr self,
        IntPtr status,
        IntPtr context,
        IntPtr inMsg,
        IntPtr outMsg)
    {
        try
        {
            Functions[GetId(self)].Execute(status, context, inMsg, outMsg);
        }
        catch (Exception ex)
        {
            SetError(status, ex.Message);
        }
    }

    /// <summary>Identifiant d'objet stocké après les deux pointeurs de l'objet CLoop.</summary>
    private static int GetId(IntPtr self) => Marshal.ReadInt32(self, FirebirdUdrAbi.ObjectIdOffset);

    /// <summary>
    /// Adresse d'une méthode d'interface : <c>vtable = objet[1]</c>, puis
    /// <c>vtable[indice]</c>. Les indices viennent de <see cref="FirebirdUdrAbi"/>.
    /// </summary>
    internal static IntPtr Method(IntPtr instance, int slot)
    {
        var vtable = Marshal.ReadIntPtr(instance, IntPtr.Size);
        return Marshal.ReadIntPtr(vtable, slot * IntPtr.Size);
    }

    /// <summary>Appelle <c>IMessageMetadata::getXxx(..., uint index)</c> et rend un <c>uint</c>.</summary>
    internal static uint GetUInt(IntPtr metadata, IntPtr status, int slot, uint index)
    {
        var call = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, uint>)Method(metadata, slot);
        return call(metadata, status, index);
    }

    /// <summary>Appelle <c>IMessageMetadata::getXxx(..., uint index)</c> et rend un <c>int</c>.</summary>
    internal static int GetInt(IntPtr metadata, IntPtr status, int slot, uint index)
    {
        var call = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, int>)Method(metadata, slot);
        return call(metadata, status, index);
    }

    /// <summary>Libère une interface CLoop (<c>IReferenceCounted::release</c>), si non nulle.</summary>
    internal static void Release(IntPtr instance)
    {
        if (instance != 0)
        {
            ((delegate* unmanaged[Cdecl]<IntPtr, int>)Method(
                instance,
                FirebirdUdrAbi.ReferenceRelease))(instance);
        }
    }

    /// <summary>Vrai si le vecteur d'état contient au moins une erreur.</summary>
    internal static bool HasErrors(IntPtr status)
    {
        if (status == 0)
        {
            return false;
        }

        var getState = (delegate* unmanaged[Cdecl]<IntPtr, uint>)Method(
            status,
            FirebirdUdrAbi.StatusGetState);

        return (getState(status) & FirebirdUdrAbi.StatusErrorFlag) != 0;
    }

    /// <summary>
    /// Construit un vecteur d'état <c>isc_arg_gds</c>/<c>isc_random</c>/<c>isc_arg_string</c>
    /// et le publie : le message managé remonte tel quel dans l'erreur Firebird.
    /// </summary>
    internal static void SetError(IntPtr status, string message)
    {
        if (status == 0)
        {
            return;
        }

        var text = Marshal.StringToHGlobalAnsi(message);
        var vector = Marshal.AllocHGlobal(FirebirdUdrAbi.StatusVectorEntries * IntPtr.Size);

        // Volontairement non libérés : Firebird peut conserver le vecteur jusqu'à la
        // fin de l'instruction. Le volume est négligeable (erreurs exceptionnelles) et
        // cette lifetime évite toute hypothèse sur la copie faite par IStatus.
        Marshal.WriteIntPtr(vector, 0, (IntPtr)FirebirdUdrAbi.IscArgGds);
        Marshal.WriteIntPtr(
            vector,
            IntPtr.Size,
            (IntPtr)FirebirdUdrAbi.IscRandom);
        Marshal.WriteIntPtr(
            vector,
            2 * IntPtr.Size,
            (IntPtr)FirebirdUdrAbi.IscArgString);
        Marshal.WriteIntPtr(vector, 3 * IntPtr.Size, text);
        Marshal.WriteIntPtr(
            vector,
            4 * IntPtr.Size,
            (IntPtr)FirebirdUdrAbi.IscArgEnd);

        var setErrors = (delegate* unmanaged[Cdecl]<IntPtr, uint, IntPtr, void>)Method(
            status,
            FirebirdUdrAbi.StatusSetErrors);
        setErrors(status, FirebirdUdrAbi.StatusVectorEntries, vector);
    }

    /// <summary>
    /// Alloue une vtable : <c>[dummy=0] [version] [méthodes…]</c>. La mémoire n'est
    /// jamais libérée (le module vit aussi longtemps que le processus hôte).
    /// </summary>
    private static IntPtr CreateVtable(int version, params IntPtr[] methods)
    {
        var slots = methods.Length + FirebirdUdrAbi.VtableHeaderEntries;
        var memory = Marshal.AllocHGlobal(slots * IntPtr.Size);

        Marshal.WriteIntPtr(memory, 0, IntPtr.Zero);
        Marshal.WriteIntPtr(memory, IntPtr.Size, (IntPtr)version);

        for (var i = 0; i < methods.Length; i++)
        {
            Marshal.WriteIntPtr(
                memory,
                (i + FirebirdUdrAbi.VtableFirstMethod) * IntPtr.Size,
                methods[i]);
        }

        return memory;
    }

    /// <summary>Alloue un objet CLoop : <c>[dummy] [vtable] [identifiant]</c>.</summary>
    private static IntPtr CreateObject(IntPtr vtable, int id)
    {
        var memory = Marshal.AllocHGlobal(FirebirdUdrAbi.ObjectSize);
        Marshal.WriteIntPtr(memory, 0, IntPtr.Zero);
        Marshal.WriteIntPtr(memory, IntPtr.Size, vtable);
        Marshal.WriteInt32(memory, FirebirdUdrAbi.ObjectIdOffset, id);
        return memory;
    }
}

/// <summary>
/// Gestion commune des métadonnées d'une fonction : offsets, indicateurs de NULL et
/// longueurs des paramètres d'entrée/sortie, lus une seule fois dans <c>setup</c>.
///
/// <para>
/// Un message Firebird est un bloc d'octets : chaque paramètre a un décalage
/// (<c>getOffset</c>), un indicateur de NULL (<c>getNullOffset</c>) et, pour les
/// VARCHAR, une longueur (<c>getLength</c>) qui inclut le préfixe de 2 octets.
/// </para>
/// </summary>
internal abstract class FunctionDefinition
{
    private readonly int[] _inOffsets = new int[FirebirdUdrAbi.MaxParameters];
    private readonly int[] _inNulls = new int[FirebirdUdrAbi.MaxParameters];
    private readonly int[] _inLengths = new int[FirebirdUdrAbi.MaxParameters];
    private readonly int[] _outOffsets = new int[FirebirdUdrAbi.MaxParameters];
    private readonly int[] _outNulls = new int[FirebirdUdrAbi.MaxParameters];

    protected FunctionDefinition(string entryPoint) => EntryPoint = entryPoint;

    /// <summary>Nom de la fonction tel que déclaré dans <c>EXTERNAL NAME 'module!nom'</c>.</summary>
    public string EntryPoint { get; }

    /// <summary>Nombre de paramètres d'entrée effectivement lus.</summary>
    protected int InCount { get; private set; }

    /// <summary>Nombre de paramètres de sortie effectivement lus.</summary>
    protected int OutCount { get; private set; }

    /// <summary>Décalage de la valeur du paramètre d'entrée dans le message.</summary>
    protected int InOffset(int index) => _inOffsets[index];

    /// <summary>Décalage de l'indicateur de NULL du paramètre d'entrée.</summary>
    protected int InNull(int index) => _inNulls[index];

    /// <summary>Longueur déclarée du paramètre d'entrée (VARCHAR : préfixe compris).</summary>
    protected int InLength(int index) => _inLengths[index];

    /// <summary>Décalage de la valeur du paramètre de sortie.</summary>
    protected int OutOffset(int index) => _outOffsets[index];

    /// <summary>Décalage de l'indicateur de NULL du paramètre de sortie.</summary>
    protected int OutNull(int index) => _outNulls[index];

    /// <summary>Lit les métadonnées d'entrée et de sortie, puis applique <see cref="Validate"/>.</summary>
    public void Setup(IntPtr status, IntPtr metadata)
    {
        var input = GetMetadata(metadata, status, FirebirdUdrAbi.MetadataBuilderGetInput);
        var output = GetMetadata(metadata, status, FirebirdUdrAbi.MetadataBuilderGetOutput);

        try
        {
            if (input == 0 || output == 0)
            {
                UdrPlugin.SetError(status, "Métadonnées d'entrée/sortie indisponibles.");
                return;
            }

            InCount = Math.Min(
                (int)UdrPlugin.GetUInt(input, status, FirebirdUdrAbi.MetadataGetCount, 0),
                _inOffsets.Length);
            OutCount = Math.Min(
                (int)UdrPlugin.GetUInt(output, status, FirebirdUdrAbi.MetadataGetCount, 0),
                _outOffsets.Length);

            for (var i = 0; i < InCount; i++)
            {
                _inOffsets[i] = (int)UdrPlugin.GetUInt(
                    input, status, FirebirdUdrAbi.MetadataGetOffset, (uint)i);
                _inNulls[i] = (int)UdrPlugin.GetUInt(
                    input, status, FirebirdUdrAbi.MetadataGetNullOffset, (uint)i);
                _inLengths[i] = (int)UdrPlugin.GetUInt(
                    input, status, FirebirdUdrAbi.MetadataGetLength, (uint)i);
            }

            for (var i = 0; i < OutCount; i++)
            {
                _outOffsets[i] = (int)UdrPlugin.GetUInt(
                    output, status, FirebirdUdrAbi.MetadataGetOffset, (uint)i);
                _outNulls[i] = (int)UdrPlugin.GetUInt(
                    output, status, FirebirdUdrAbi.MetadataGetNullOffset, (uint)i);
            }

            Validate(input, output, status);
        }
        finally
        {
            UdrPlugin.Release(input);
            UdrPlugin.Release(output);
        }
    }

    /// <summary>Traite la ligne courante : lit <paramref name="inMsg"/>, écrit <paramref name="outMsg"/>.</summary>
    public abstract void Execute(IntPtr status, IntPtr context, IntPtr inMsg, IntPtr outMsg);

    /// <summary>Contrôle spécifique de la fonction (types et nombre de paramètres).</summary>
    protected virtual void Validate(IntPtr input, IntPtr output, IntPtr status)
    {
    }

    /// <summary>Appelle <c>IMetadataBuilder::getMessageMetadata</c> pour une direction.</summary>
    protected static unsafe IntPtr GetMetadata(IntPtr metadata, IntPtr status, int slot)
    {
        var call = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)UdrPlugin.Method(
            metadata,
            slot);
        return call(metadata, status);
    }
}

/// <summary>
/// Fonction de test ABI : somme des paramètres entiers.
///
/// <para>
/// Elle sert à vérifier que la mécanique CLoop fonctionne (enregistrement, offsets,
/// indicateurs de NULL) avant de tester le traitement BLOB : si <c>sum_args(1,2,3)</c>
/// renvoie 6, la chaîne d'appel est saine. Si un paramètre est NULL, la sortie est NULL.
/// </para>
/// </summary>
internal sealed class SumArgsFunction : FunctionDefinition
{
    public SumArgsFunction() : base(FirebirdUdrAbi.SumArgsEntryPoint)
    {
    }

    public override void Execute(IntPtr status, IntPtr context, IntPtr inMsg, IntPtr outMsg)
    {
        var outNull = outMsg + OutNull(0);
        Marshal.WriteInt16(outNull, FirebirdUdrAbi.Null);

        for (var i = 0; i < InCount; i++)
        {
            if (Marshal.ReadInt16(inMsg + InNull(i)) != FirebirdUdrAbi.NotNull)
            {
                return;
            }
        }

        var sum = 0;

        for (var i = 0; i < InCount; i++)
        {
            sum += Marshal.ReadInt32(inMsg + InOffset(i));
        }

        Marshal.WriteInt32(outMsg + OutOffset(0), sum);
        Marshal.WriteInt16(outNull, FirebirdUdrAbi.NotNull);
    }
}

