-- Creates the application's database and a dedicated, NON-superuser login role.
-- Run via setup-database.ps1 (which supplies :app_password). Safe to re-run.
--
-- Why a dedicated role instead of using "postgres"?
-- Principle of least privilege: if the app's credentials leak, the attacker gets one
-- database, not the whole server (no creating databases, no superuser powers).

-- 1. Login role for the API (created only if it doesn't exist yet).
SELECT 'CREATE ROLE aisupport_app LOGIN'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'aisupport_app') \gexec

-- Always (re)set the password, so re-running the script keeps it in sync with user-secrets.
ALTER ROLE aisupport_app WITH LOGIN PASSWORD :'app_password';

-- 2. Database owned by that role. As owner it can create tables, which EF Core
--    migrations need (Chunk 2.1). In PostgreSQL 15+ the "public" schema belongs to
--    the database owner, so no extra GRANTs are required.
SELECT 'CREATE DATABASE aisupport OWNER aisupport_app ENCODING ''UTF8'''
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'aisupport') \gexec

-- 3. Don't let other non-superuser roles on this server connect to our database.
REVOKE CONNECT ON DATABASE aisupport FROM PUBLIC;
GRANT CONNECT ON DATABASE aisupport TO aisupport_app;
