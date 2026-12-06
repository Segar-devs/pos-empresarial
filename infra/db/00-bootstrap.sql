-- ============================================================================
--  POS EMPRESARIAL — Bootstrap de base de datos de desarrollo
--  PostgreSQL 17.9  ·  ejecutar desde pgAdmin 4 → Query Tool
--
--  Crea un rol de aplicación SIN privilegios de superusuario y una base de
--  desarrollo. La aplicación nunca se conecta como 'postgres'.
-- ============================================================================

-- ----------------------------------------------------------------------------
-- BLOQUE 1 — conectado al servidor, base de datos "postgres"
-- ----------------------------------------------------------------------------

CREATE ROLE pos_app WITH LOGIN PASSWORD 'PosDev_9f4Kq2Lm7Xz1';

CREATE DATABASE pos_dev
    WITH OWNER = pos_app
         ENCODING = 'UTF8'
         TEMPLATE = template0;

-- ----------------------------------------------------------------------------
-- BLOQUE 2 — cambiar la base de datos a "pos_dev" en el desplegable de
--           pgAdmin y ejecutar solo lo que sigue.
-- ----------------------------------------------------------------------------

-- Búsqueda de productos por similitud y sin tildes.
CREATE EXTENSION IF NOT EXISTS pg_trgm;
CREATE EXTENSION IF NOT EXISTS unaccent;

-- La aplicación es dueña de su esquema.
GRANT ALL ON SCHEMA public TO pos_app;
ALTER SCHEMA public OWNER TO pos_app;

-- ----------------------------------------------------------------------------
-- Verificación. Debe devolver dos filas.
-- ----------------------------------------------------------------------------
SELECT extname FROM pg_extension WHERE extname IN ('pg_trgm', 'unaccent');
