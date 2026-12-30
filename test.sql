-- Vérification du module FbExpertUdrHtml (à exécuter après installation dans plugins/udr)
-- isql : SET TERM n'est pas nécessaire pour ces déclarations sans ';' interne.

CREATE OR ALTER FUNCTION SUM_ARGS (N1 INTEGER, N2 INTEGER, N3 INTEGER)
RETURNS INTEGER
EXTERNAL NAME 'FbExpertUdrHtml!sum_args'
ENGINE udr;

SELECT SUM_ARGS(1, 2, 3) FROM RDB$DATABASE;
-- 6

CREATE OR ALTER FUNCTION HTML_CLEAN (
    HTML BLOB SUB_TYPE TEXT CHARACTER SET UTF8,
    SUPPRESS_IMG BOOLEAN DEFAULT FALSE,
    SUPPRESS_LINK BOOLEAN DEFAULT FALSE,
    SUPPRESS_TABLE BOOLEAN DEFAULT FALSE,
    SUPPRESS_LIST BOOLEAN DEFAULT FALSE,
    SUPPRESS_HEADING BOOLEAN DEFAULT FALSE,
    SOURCE_CHARSET VARCHAR(31) CHARACTER SET UTF8 DEFAULT 'UTF8',
    TARGET_CHARSET VARCHAR(31) CHARACTER SET UTF8 DEFAULT 'UTF8',
    TEXT_ONLY BOOLEAN DEFAULT FALSE
)
RETURNS BLOB SUB_TYPE TEXT CHARACTER SET UTF8
EXTERNAL NAME 'FbExpertUdrHtml!html_clean'
ENGINE udr;

-- Par défaut (tout false) : liens et images sûrs conservés, scripts/styles retirés.
SELECT CAST(
         HTML_CLEAN(CAST(
           '<p class="x">Hello <a href="http://x">world</a><img src="x"></p>'
           AS BLOB SUB_TYPE TEXT CHARACTER SET UTF8))
         AS VARCHAR(4000))
FROM RDB$DATABASE;
-- <p>Hello <a href="http://x">world</a><img src="x"></p>

-- Suppression des liens et des images.
SELECT CAST(
         HTML_CLEAN(CAST(
           '<p class="x">Hello <a href="http://x">world</a><img src="x"></p>'
           AS BLOB SUB_TYPE TEXT CHARACTER SET UTF8), TRUE, TRUE)
         AS VARCHAR(4000))
FROM RDB$DATABASE;
-- <p>Hello world</p>

-- URL dangereuses : javascript:, data:, vbscript:, file: sont toujours refusées.
SELECT CAST(
         HTML_CLEAN(CAST(
           '<p><a href="javascript:alert(1)">A</a><img src="data:image/png;base64,AAAA"></p>'
           AS BLOB SUB_TYPE TEXT CHARACTER SET UTF8))
         AS VARCHAR(4000))
FROM RDB$DATABASE;
-- <p>A</p>

SELECT HTML_CLEAN(NULL) IS NULL FROM RDB$DATABASE;
-- TRUE (1)
