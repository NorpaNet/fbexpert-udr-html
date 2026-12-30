# UDR C# — prototype `html_clean` (NativeAOT)

> Dépôt autonome extrait du projet FbExpert (`tools/udr-html`).

Module UDR écrit **directement en C#**, sans la bibliothèque de Jiří Činčura, en
s'appuyant sur la même technique de vtables CLoop que l'API OO de Firebird utilisée
dans FbExpert.

Le module exporte `firebird_udr_plugin`, enregistre deux fonctions :

| Entrée SQL | Rôle |
|---|---|
| `FbExpertUdrHtml!sum_args` | smoke test ABI : somme de 3 entiers |
| `FbExpertUdrHtml!html_clean` | nettoyage HTML : BLOB texte UTF-8 en entrée, BLOB texte UTF-8 en sortie |

## Fonction `html_clean`

Par défaut, les **liens et images sûrs sont conservés** (URL `http`, `https`,
`mailto` pour les liens, ou relative), mais tous leurs attributs de présentation
(`class`, `id`, `style`, `target`, événements…) sont supprimés. Les scripts,
styles, iframes, objets, formulaires et URL `javascript:`/`data:` sont **toujours**
supprimés.

Options (toutes à `FALSE` par défaut) :

| Paramètre | Effet quand `TRUE` |
|---|---|
| `SUPPRESS_IMG` | supprime les images |
| `SUPPRESS_LINK` | déroule les liens `<a>` (conserve le texte) |
| `SUPPRESS_TABLE` | déroule les tableaux (conserve le texte) |
| `SUPPRESS_LIST` | déroule les listes (conserve le texte) |
| `SUPPRESS_HEADING` | déroule les titres `h1`…`h6` |

Le reste du nettoyage :

- conserve une liste blanche de balises HTML 3/4 (`p`, `br`, `b`, `i`, `ul`,
  `ol`, `li`, `table`, `tr`, `td`, `h1`…`h6`, `blockquote`, `pre`, `code`…) ;
- supprime **tous les attributs** (`class`, `id`, `style`, `href` des éléments
  non sûrs, `src`, `onclick`…), sauf `colspan`/`rowspan` sur `td`/`th` ;
- supprime les commentaires, le `head`, `title`, `meta`, `link`, `base` ;
- déroule les balises inconnues en gardant leur texte.

### Balises vides et fragments incomplets

- Une balise inline devenue vide après le nettoyage (`<i class="flag"></i>` quand
  les liens/images sont supprimés) est retirée, avec les blancs qu'elle contenait.
  Les cellules `<td></td>` et les blocs structurants sont conservés.
- Un fragment qui commence par du texte est conservé tel quel : le nettoyeur ne
  fabrique pas de balise manquante.
- Une balise fermante orpheline (`</div>` sans ouverture) est ignorée.
- Un `<` isolé (`Essais < F1`) devient `&lt;`.
- Une balise ouvrante non refermée est refermée automatiquement, de la plus interne
  à la plus externe (`<div><b>Texte` → `<div><b>Texte</b></div>`) ; une balise
  inline vide non refermée est supprimée.
- Un élément dangereux non refermé (`<script>…` sans `</script>`) est supprimé
  jusqu'à la fin du fragment.

## Construire

Windows x64 :

```powershell
dotnet publish -c Release -r win-x64
# → bin/Release/net10.0/win-x64/publish/FbExpertUdrHtml.dll
```

Linux x64 (sur une machine Linux) — script fourni, qui publie puis installe le module
dans les kits FbExpert (ou dans un dossier `--target`) :

```bash
sudo bash build-linux.sh --kits 5.0
# → /var/lib/fbexpert/engines/5.0/plugins/udr/FbExpertUdrHtml.so

# compilation seule, sans installation :
bash build-linux.sh --no-install
```

Équivalent manuel :

```bash
dotnet publish -c Release -r linux-x64
# → bin/Release/net10.0/linux-x64/publish/FbExpertUdrHtml.so
```

Prérequis Linux : SDK **.NET 10**, `clang` et `zlib-devel` (NativeAOT).
`--install-deps` les installe via `dnf`.

> La compilation croisée Windows → Linux n'est **pas** prise en charge par NativeAOT
> (`error : Cross-OS native compilation is not supported`). Le `.so` doit être produit
> sur Linux : la VM FbExpert elle-même, une machine de build, ou un conteneur.

Le module est **NativeAOT** : le runtime .NET est inclus, aucune installation
de .NET n'est nécessaire sur la machine Firebird/FbExpert.

Tests unitaires du nettoyeur HTML (xUnit) :

```bash
dotnet test tests/FbExpert.Udr.Html.Tests/FbExpert.Udr.Html.Tests.csproj -c Release
```

## Installer

Copier le binaire dans le kit :

```text
%LOCALAPPDATA%\FbExpert\engines\5.0\plugins\udr\FbExpertUdrHtml.dll
```

ou, sur Linux :

```text
~/.local/share/FbExpert/engines/5.0/plugins/udr/FbExpertUdrHtml.so
```

La page **`/udr`** de FbExpert permet aussi de l'installer (téléversement ou
chemin local), de vérifier l'architecture et le symbole `firebird_udr_plugin`,
puis de le tester.

## Déclarer dans Firebird

```sql
CREATE OR ALTER FUNCTION HTML_CLEAN (
    HTML BLOB SUB_TYPE TEXT CHARACTER SET UTF8,
    SUPPRESS_IMG     BOOLEAN DEFAULT FALSE,
    SUPPRESS_LINK    BOOLEAN DEFAULT FALSE,
    SUPPRESS_TABLE   BOOLEAN DEFAULT FALSE,
    SUPPRESS_LIST    BOOLEAN DEFAULT FALSE,
    SUPPRESS_HEADING BOOLEAN DEFAULT FALSE,
    SOURCE_CHARSET   VARCHAR(31) CHARACTER SET UTF8 DEFAULT 'UTF8',
    TARGET_CHARSET   VARCHAR(31) CHARACTER SET UTF8 DEFAULT 'UTF8',
    TEXT_ONLY        BOOLEAN DEFAULT FALSE
)
RETURNS BLOB SUB_TYPE TEXT CHARACTER SET UTF8
EXTERNAL NAME 'FbExpertUdrHtml!html_clean'
ENGINE udr;
```

`TEXT_ONLY` renvoie du texte brut au lieu de HTML assaini : toutes les balises sont
retirées, les entités décodées (`&amp;` → `&`, `&nbsp;` → espace) et les blancs
normalisés. Une espace sépare les blocs (`<p>`, `<div>`, `<br>`, cellules de tableau…)
pour ne pas coller deux mots. Dans ce mode, la page est convertie d'un bloc (mémoire
proportionnelle à la taille de la page) ; le mode HTML, lui, reste en streaming.

Test :

```sql
SELECT CAST(
    HTML_CLEAN(CAST('<p class="x">Hello <b>world</b><script>alert(1)</script>'
                    '<a href="http://x">link</a><img src="x"></p>'
                    AS BLOB SUB_TYPE TEXT CHARACTER SET UTF8), TRUE, TRUE)
    AS VARCHAR(4000))
FROM RDB$DATABASE;
-- <p>Hello <b>world</b>link</p>
```

Pour une base **WIN1252** (octets bruts), déclarez le BLOB et les charsets :

```sql
CREATE OR ALTER FUNCTION HTML_CLEAN (
    HTML BLOB SUB_TYPE TEXT CHARACTER SET WIN1252,
    ...,
    SOURCE_CHARSET VARCHAR(31) CHARACTER SET UTF8 DEFAULT 'WIN1252',
    TARGET_CHARSET VARCHAR(31) CHARACTER SET UTF8 DEFAULT 'WIN1252'
)
RETURNS BLOB SUB_TYPE TEXT CHARACTER SET WIN1252
EXTERNAL NAME 'FbExpertUdrHtml!html_clean'
ENGINE udr;

-- appel explicite (les options restent FALSE) :
SELECT HTML_CLEAN(TXT, FALSE, FALSE, FALSE, FALSE, FALSE, 'WIN1252', 'WIN1252')
FROM T;
```

`SOURCE_CHARSET`/`TARGET_CHARSET` acceptent UTF8, WIN1250…1258, ISO8859-x,
KOI8R/U, NONE/OCTETS (Latin-1), ASCII… Le module demande `getCharSet=NONE`
pour recevoir les octets bruts ; la conversion est faite avec
`Encoding.GetEncoding` + `CodePagesEncodingProvider`.

Nettoyage d'une colonne :

```sql
UPDATE MP_BLOG
   SET DESCRIPTION = HTML_CLEAN(DESCRIPTION, TRUE, TRUE)
 WHERE DESCRIPTION IS NOT NULL;
```

## Performance (prototype)

Validation Linux (Fedora 44, Firebird 6.0, port 4050, `linux-x64` NativeAOT),
mode **streaming** : **50 000 pages** d'environ 1,3 Ko nettoyées et réécrites en
**~2,6–2,7 s**, soit environ **18 500–19 000 lignes/s** (≈ une minute pour un
million de pages). Le débit réel dépend surtout des BLOB (lecture/écriture,
taille des pages) et du nombre d'appels UDR ; mesurez sur une copie de la base
avant les millions de pages. Le mode streaming privilégie une mémoire bornée
plutôt que le débit brut du parseur complet.

## Contraintes du prototype

- **Charset explicite** : `SOURCE_CHARSET` / `TARGET_CHARSET` (défaut `UTF8`), via
  `Encoding.GetEncoding` + `CodePagesEncodingProvider`. Le module demande `getCharSet=NONE`
  pour recevoir les octets bruts du BLOB ; pour une base WIN1252, passez
  `'WIN1252', 'WIN1252'`. Testé sur une base WIN1252 avec des octets réels (`café déjà vu`).
- **Mémoire bornée** : lecture et écriture par segments (32 Ko), parseur incrémental ;
  plus de chargement complet de la page ni de limite 64 Mo.
- Aucun décodage des entités HTML (`&amp;`, `&nbsp;`…) : elles sont conservées.
- Pas de traitement des balises non fermées au-delà du comportement décrit.
- UDR déclaré **une fois** : `setup` lit les offsets des messages, `execute`
  est appelé par ligne. C'est l'avantage du cycle de vie UDR par rapport à un
  UDF qui devrait réinitialiser ses buffers à chaque appel.
- Un module chargé par le processus ne peut pas être remplacé avant redémarrage
  de FbExpert.
- Runtime .NET dans le processus Firebird : un crash managé tue l'application
  hôte. À valider sur une copie avant un import de masse.

## Architecture

- `[UnmanagedCallersOnly(EntryPoint = "firebird_udr_plugin")]` exporte le point
  d'entrée natif.
- Les interfaces `IUdrPlugin`, `IUdrFunctionFactory`, `IExternalFunction`,
  `IExternalContext`, `IMessageMetadata`, `IAttachment` et `IBlob` sont
  appelées via des vtables CLoop construites à la main
  (`dummy`, `version`, méthodes).
- `setup` capture les offsets/null-offsets des métadonnées.
- `execute` ouvre le BLOB d'entrée avec `IAttachment::openBlob`, lit les
  segments (`IBlob::getSegment`), les décode en UTF-8 avec un `Decoder`
  incrémental, alimente `HtmlStreamSanitizer`, puis réécrit les fragments
  nettoyés en segments (`createBlob` + `putSegment` + `close`).
- `HtmlStreamSanitizer` conserve l'état des balises ouvertes, des commentaires
  et des éléments dangereux à ignorer entre deux segments.

## Constantes et ABI

Toutes les valeurs d'ABI sont centralisées dans **`FirebirdUdrAbi.cs`** : aucun
indice de vtable ni code d'erreur n'est écrit « en dur » dans le reste du code.

| Domaine | Constantes | Source Firebird |
|---|---|---|
| Disposition CLoop | `VtableFirstMethod = 2`, `ObjectIdOffset`, `ObjectSize` | `IdlFbInterfaces.h` |
| Versions d'interface | `FactoryVersion = 3`, `FunctionVersion = 3` | `IdlFbInterfaces.h` |
| `IUdrPlugin` | `UdrPluginRegisterFunction = 3` | `IUdrPlugin` |
| `IStatus` | `StatusGetState = 4`, `StatusSetErrors = 5`, `StatusErrorFlag = 0x2` | `IStatus` |
| Vecteur d'état | `IscArgGds = 1`, `IscArgString = 2`, `IscArgEnd = 0`, `IscRandom = 335544382`, `StatusVectorEntries = 5` | `iberror.h` |
| `IExternalContext` | `ContextGetAttachment = 4`, `ContextGetTransaction = 5` | `IExternalContext` |
| `IMessageMetadata` | `getCount = 4`, `getType = 9`, `getSubType = 11`, `getLength = 12`, `getOffset = 15`, `getNullOffset = 16` | `IMessageMetadata` |
| Métadonnées | `MetadataBuilderGetInput/Output = 6/7` | `IMetadataBuilder` |
| BLOB | `SqlBlob = 520`, `BlobSubTypeText = 1`, `SegmentSize = 32768` | `ibase.h` |
| `IAttachment` / `IBlob` | `createBlob = 9`, `openBlob = 10` ; `getSegment = 5`, `putSegment = 6`, `cancel = 10`, `close = 11` | `IAttachment`, `IBlob` |
| Références | `ReferenceRelease = 3` | `IReferenceCounted` |
| Messages | `NotNull = 0`, `Null = 1`, `VarcharLengthPrefix = 2`, `MaxParameters = 16` | — |
| Charsets | `RawCharsetName = "NONE"`, `DefaultCharset = "UTF8"` | — |

**Règle** : toute nouvelle constante d'ABI est ajoutée dans `FirebirdUdrAbi.cs` avec sa
référence (interface, slot, fichier Firebird) ; le code métier ne manipule que des noms.

## Fichiers

- `FirebirdUdrAbi.cs` : constantes d'ABI (slots, vecteur d'état, types SQL, BLOB) documentées.
- `UdrPlugin.cs` : hôte UDR, vtables, métadonnées, fonction `sum_args`.
- `HtmlCleanFunction.cs` : fonction `html_clean`, lecture/écriture BLOB, options.
- `HtmlSanitizer.cs` : parseur/nettoyeur HTML complet + `HtmlStreamSanitizer` (testés par
  `tests/FbExpert.Udr.Html.Tests/HtmlSanitizerTests.cs`).
- `build.ps1` : publication + copie dans le kit Windows.
- `build-linux.sh` : publication Linux + installation dans les kits FbExpert.
- `test.sql` : déclarations et exemples de vérification (`sum_args`, `html_clean`, NULL).
- `.github/workflows/ci.yml` : tests et publication NativeAOT Linux/Windows.
- `tests/FbExpert.Udr.Html.Tests/` : tests unitaires xUnit du sanitiser HTML.
