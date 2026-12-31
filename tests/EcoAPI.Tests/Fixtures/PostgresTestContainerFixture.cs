using EcoBO.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace EcoAPI.Tests.Fixtures;

[CollectionDefinition("PostgresIntegration")]
public sealed class PostgresIntegrationCollection : ICollectionFixture<PostgresTestContainerFixture>
{
}

public sealed class PostgresTestContainerFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("eco_test")
        .WithUsername("eco_test")
        .WithPassword("eco_test_pwd")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        // TODO(BE-06): replace bootstrap SQL with database/migrations/*.sql
        const string bootstrapSql = """
            CREATE SCHEMA IF NOT EXISTS identity;
            CREATE SCHEMA IF NOT EXISTS userservices;

            CREATE TABLE IF NOT EXISTS identity.users (
                id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
                username text NOT NULL UNIQUE,
                email text NOT NULL UNIQUE,
                phone_number text UNIQUE,
                password_hash text,
                security_stamp text DEFAULT (gen_random_uuid())::text,
                status smallint NOT NULL DEFAULT 1,
                email_confirmed boolean DEFAULT false,
                phone_number_confirmed boolean DEFAULT false,
                two_factor_enabled boolean DEFAULT false,
                avatar_url text,
                role text NOT NULL DEFAULT 'user'::text,
                created_at timestamptz DEFAULT now(),
                updated_at timestamptz DEFAULT now(),
                deleted_at timestamptz
            );

            CREATE TABLE IF NOT EXISTS userservices.community_posts (
                id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
                user_id uuid NOT NULL REFERENCES identity.users(id),
                title varchar(255) NOT NULL,
                slug varchar(300) NOT NULL UNIQUE,
                content text NOT NULL,
                media_urls text[],
                metadata jsonb,
                thumbnail_url text,
                view_count integer DEFAULT 0,
                comment_count integer DEFAULT 0,
                like_count integer DEFAULT 0,
                status varchar(20) DEFAULT 'PUBLISHED'::character varying,
                created_at timestamptz DEFAULT now(),
                updated_at timestamptz DEFAULT now(),
                deleted_at timestamptz
            );

            CREATE TABLE IF NOT EXISTS userservices.community_hashtags (
                id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
                tag_name varchar(50) NOT NULL UNIQUE,
                usage_count integer DEFAULT 0,
                created_at timestamptz DEFAULT now()
            );

            CREATE TABLE IF NOT EXISTS userservices.community_post_tags (
                post_id uuid NOT NULL REFERENCES userservices.community_posts(id) ON DELETE CASCADE,
                hashtag_id uuid NOT NULL REFERENCES userservices.community_hashtags(id) ON DELETE CASCADE,
                created_at timestamptz DEFAULT now(),
                PRIMARY KEY (post_id, hashtag_id)
            );

            CREATE TABLE IF NOT EXISTS userservices.community_interactions (
                id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
                user_id uuid NOT NULL REFERENCES identity.users(id),
                target_id uuid NOT NULL,
                target_type varchar(20) NOT NULL,
                interaction_type varchar(20) DEFAULT 'LIKE'::character varying,
                created_at timestamptz DEFAULT now(),
                CONSTRAINT uq_user_interaction UNIQUE (user_id, target_id, target_type)
            );

            CREATE TABLE IF NOT EXISTS userservices.community_comments (
                id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
                post_id uuid NOT NULL REFERENCES userservices.community_posts(id),
                user_id uuid NOT NULL REFERENCES identity.users(id),
                parent_comment_id uuid REFERENCES userservices.community_comments(id) ON DELETE CASCADE,
                content text NOT NULL,
                media_url text,
                created_at timestamptz DEFAULT now(),
                updated_at timestamptz DEFAULT now(),
                deleted_at timestamptz
            );

            CREATE TABLE IF NOT EXISTS userservices.community_events (
                id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
                title text NOT NULL,
                slug text NOT NULL UNIQUE,
                thumbnail_url text,
                description text,
                location text NOT NULL,
                start_date timestamptz NOT NULL,
                end_date timestamptz NOT NULL,
                max_participants integer,
                current_participants integer DEFAULT 0,
                status varchar(20) NOT NULL DEFAULT 'DRAFT'::character varying,
                created_at timestamptz DEFAULT now(),
                updated_at timestamptz DEFAULT now(),
                created_by uuid REFERENCES identity.users(id) ON DELETE SET NULL
            );

            CREATE TABLE IF NOT EXISTS userservices.event_registrations (
                id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
                event_id uuid NOT NULL REFERENCES userservices.community_events(id),
                user_id uuid REFERENCES identity.users(id) ON DELETE SET NULL,
                participant_name text NOT NULL,
                participant_email text NOT NULL,
                participant_phone text,
                status varchar(20) NOT NULL DEFAULT 'REGISTERED'::character varying,
                registered_at timestamptz DEFAULT now(),
                updated_at timestamptz DEFAULT now()
            );
            """;

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(bootstrapSql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    public EcoDbContext CreateDbContext(SqlQueryCounterInterceptor? counter = null)
    {
        var optionsBuilder = new DbContextOptionsBuilder<EcoDbContext>()
            .UseNpgsql(ConnectionString);

        if (counter is not null)
        {
            optionsBuilder.AddInterceptors(counter);
        }

        return new EcoDbContext(optionsBuilder.Options);
    }

    public async Task ResetDatabaseAsync()
    {
        const string truncateSql = """
            TRUNCATE TABLE
                userservices.event_registrations,
                userservices.community_events,
                userservices.community_comments,
                userservices.community_interactions,
                userservices.community_post_tags,
                userservices.community_hashtags,
                userservices.community_posts,
                identity.users
            RESTART IDENTITY CASCADE;
            """;

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(truncateSql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync();
    }
}
