using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PortalSantaCasa.Server.Context;
using PortalSantaCasa.Server.DTOs;
using PortalSantaCasa.Server.Entities;
using PortalSantaCasa.Server.Interfaces;
using PortalSantaCasa.Server.Services;
using PortalSantaCasa.Server.Utils;
using Xunit;

namespace PortalSantaCasa.Server.Tests;

public class CipaVotingTests
{
    [Fact]
    public async Task VoteUsesCanonicalChapaAndStoresOnlyAggregateChoice()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connection).Options;
        await using (var db = new PortalSantaCasaDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.CipaElections.Add(OpenElection());
            db.CipaCandidates.AddRange(Candidate(1), Candidate(2));
            await db.SaveChangesAsync();
            var service = new CipaVotingService(db, new EmployeeDirectory());
            Assert.Equal("00012", (await service.IdentifyAsync(1, "12", default)).Chapa);
            Assert.Empty(db.CipaVoters);
            await service.VoteAsync(new CipaVoteDto { ElectionId = 1, Chapa = "12", CandidateId = 1 }, default);
        }

        await using (var db = new PortalSantaCasaDbContext(options))
        {
            var service = new CipaVotingService(db, new EmployeeDirectory());
            Assert.Equal("already_voted", (await Assert.ThrowsAsync<CipaVotingException>(
                () => service.IdentifyAsync(1, "00012", default))).Code);
            Assert.Equal("already_voted", (await Assert.ThrowsAsync<CipaVotingException>(
                () => service.VoteAsync(new CipaVoteDto { ElectionId = 1, Chapa = "00012", CandidateId = 2 }, default))).Code);
            Assert.Equal("00012", (await db.CipaVoters.SingleAsync()).Chapa);
            Assert.Equal(new[] { "ElectionId", "Chapa" }, db.Model.FindEntityType(typeof(CipaVoter))!.GetProperties().Select(p => p.Name));
            Assert.Equal(new[] { 1, 0 }, await db.CipaCandidates.OrderBy(c => c.Id).Select(c => c.VoteCount).ToArrayAsync());
            Assert.Equal("candidate_list_locked", (await Assert.ThrowsAsync<CipaVotingException>(
                () => service.DeleteAsync(1, 1, default))).Code);
        }
    }

    [Fact]
    public async Task HistoryListsOnlyVotersOfTheSelectedElectionAndPreservesUnknownChapas()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new PortalSantaCasaDbContext(new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var start = new DateTimeOffset(2026, 12, 22, 13, 0, 0, TimeSpan.Zero);
        db.CipaElections.AddRange(Election(1, start, start.AddHours(1)), Election(2, start.AddHours(1), start.AddHours(2)), Election(3, start.AddHours(2), start.AddHours(3)));
        db.CipaVoters.AddRange(new CipaVoter { ElectionId = 1, Chapa = "00012" }, new CipaVoter { ElectionId = 1, Chapa = "00099" }, new CipaVoter { ElectionId = 2, Chapa = "00050" });
        await db.SaveChangesAsync();
        var directory = new EmployeeDirectory();
        var service = new CipaVotingService(db, directory);

        Assert.Null(await service.GetVoterHistoryAsync(999, default));
        Assert.Empty((await service.GetVoterHistoryAsync(3, default))!.Voters);
        Assert.Null(directory.LastBatch);
        var history = await service.GetVoterHistoryAsync(1, default);
        Assert.NotNull(history);
        Assert.Equal(1, history.Election.Id);
        Assert.False(history.DirectoryUnavailable);
        Assert.Equal(new[] { "00012", "00099" }, directory.LastBatch);
        Assert.Collection(history.Voters,
            voter => Assert.Equal(new CipaVoterHistoryEntryDto("00012", "Colaborador", "Setor"), voter),
            voter => Assert.Equal(new CipaVoterHistoryEntryDto("00099", null, null), voter));
        Assert.Equal(new[] { "Chapa", "Name", "Sector" }, typeof(CipaVoterHistoryEntryDto).GetProperties().Select(p => p.Name));

        var unavailable = await new CipaVotingService(db, new EmployeeDirectory(batchUnavailable: true)).GetVoterHistoryAsync(1, default);
        Assert.True(unavailable!.DirectoryUnavailable);
        Assert.Equal(new[] { "00012", "00099" }, unavailable.Voters.Select(v => v.Chapa));
        Assert.All(unavailable.Voters, voter => Assert.Null(voter.Name));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(60)]
    public async Task DeleteElectionRemovesItsHistoryCandidatesAndPhotosAtAnyStage(int minutesAfterStart)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new PortalSantaCasaDbContext(new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var start = new DateTimeOffset(2026, 12, 22, 13, 0, 0, TimeSpan.Zero);
        var clock = new AdjustableClock(start.AddHours(-3));
        db.CipaElections.AddRange(Election(1, start, start.AddHours(1)), Election(2, start.AddHours(-2), start.AddHours(-1)));
        await db.SaveChangesAsync();
        var service = new CipaVotingService(db, new EmployeeDirectory(), clock);
        var photos = new List<string>();
        try
        {
            for (var electionId = 1; electionId <= 2; electionId++)
            {
                using var photo = new MemoryStream(Convert.FromHexString("89504E470D0A1A0A"));
                var candidate = await service.CreateAsync(electionId, new CipaCandidateInputDto
                {
                    Name = "Candidato", Position = "Cargo", Photo = Image(photo, "foto.png", "image/png")
                }, default);
                photos.Add(candidate.PhotoUrl);
            }
            clock.Current = start.AddHours(-2);
            var otherCandidateId = await db.CipaCandidates.Where(c => c.ElectionId == 2).Select(c => c.Id).SingleAsync();
            await service.VoteAsync(new CipaVoteDto { ElectionId = 2, CandidateId = otherCandidateId, Chapa = "12" }, default);
            var candidateId = await db.CipaCandidates.Where(c => c.ElectionId == 1).Select(c => c.Id).SingleAsync();
            if (minutesAfterStart >= 0)
            {
                clock.Current = start;
                await service.VoteAsync(new CipaVoteDto { ElectionId = 1, CandidateId = candidateId, Chapa = "12" }, default);
            }
            clock.Current = start.AddMinutes(minutesAfterStart);

            Assert.True(await service.DeleteElectionAsync(1, default));
            Assert.False(await service.DeleteElectionAsync(1, default));
            Assert.Null(await service.GetVoterHistoryAsync(1, default));
            Assert.Empty(await service.GetAdminCandidatesAsync(1, default));
            Assert.Equal(2, (await service.GetAdminElectionsAsync(default)).Single().Id);
            Assert.Equal(2, (await db.CipaVoters.AsNoTracking().SingleAsync()).ElectionId);
            Assert.Equal(1, (await service.GetAdminCandidatesAsync(2, default)).Single().VoteCount);
            Assert.False(File.Exists(photos[0]));
            Assert.True(File.Exists(photos[1]));
            if (minutesAfterStart == 0)
            {
                Assert.Null((await service.GetAvailabilityAsync(default)).Election);
                Assert.Equal("election_closed", (await Assert.ThrowsAsync<CipaVotingException>(() =>
                    service.VoteAsync(new CipaVoteDto { ElectionId = 1, CandidateId = candidateId, Chapa = "12" }, default))).Code);
            }
        }
        finally
        {
            foreach (var photo in photos) UploadStorage.DeleteIfExists(photo, "Cipa");
        }
    }

    [Fact]
    public async Task DeleteElectionRollsBackHistoryAndCandidatesIfElectionDeletionFails()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new PortalSantaCasaDbContext(new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.CipaElections.Add(OpenElection());
        db.CipaCandidates.Add(Candidate(1));
        db.CipaVoters.Add(new CipaVoter { ElectionId = 1, Chapa = "00012" });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER prevent_election_delete BEFORE DELETE ON cipa_elections BEGIN SELECT RAISE(ABORT, 'test failure'); END;");
        var service = new CipaVotingService(db, new EmployeeDirectory());

        await Assert.ThrowsAsync<SqliteException>(() => service.DeleteElectionAsync(1, default));
        Assert.Equal(1, await db.CipaElections.CountAsync());
        Assert.Equal(1, await db.CipaCandidates.CountAsync());
        Assert.Equal(1, await db.CipaVoters.CountAsync());
    }

    [Fact]
    public async Task InvalidCandidateOrUnknownChapaDoesNotConsumeVote()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connection).Options;
        await using var db = new PortalSantaCasaDbContext(options);
        await db.Database.EnsureCreatedAsync();
        db.CipaElections.Add(OpenElection());
        db.CipaCandidates.Add(Candidate(1));
        await db.SaveChangesAsync();
        var service = new CipaVotingService(db, new EmployeeDirectory());

        Assert.Equal("employee_not_found", (await Assert.ThrowsAsync<CipaVotingException>(
            () => service.VoteAsync(new CipaVoteDto { ElectionId = 1, Chapa = "999", CandidateId = 1 }, default))).Code);
        Assert.Equal("candidate_not_found", (await Assert.ThrowsAsync<CipaVotingException>(
            () => service.VoteAsync(new CipaVoteDto { ElectionId = 1, Chapa = "12", CandidateId = 999 }, default))).Code);
        Assert.Empty(await db.CipaVoters.ToListAsync());
        await service.VoteAsync(new CipaVoteDto { ElectionId = 1, Chapa = "12", CandidateId = 1 }, default);
        Assert.Equal(1, await db.CipaCandidates.AsNoTracking().Select(c => c.VoteCount).SingleAsync());
    }

    [Fact]
    public async Task SimultaneousVotesFromSameChapaCountExactlyOnce()
    {
        var connectionString = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keeper = new SqliteConnection(connectionString);
        await keeper.OpenAsync();
        var options = new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connectionString).Options;
        await using (var db = new PortalSantaCasaDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.CipaElections.Add(OpenElection());
            db.CipaCandidates.AddRange(Candidate(1), Candidate(2));
            await db.SaveChangesAsync();
        }

        async Task<string> CastVote(int candidateId)
        {
            await using var db = new PortalSantaCasaDbContext(options);
            try
            {
                await new CipaVotingService(db, new EmployeeDirectory()).VoteAsync(
                    new CipaVoteDto { ElectionId = 1, Chapa = "12", CandidateId = candidateId }, default);
                return "accepted";
            }
            catch (CipaVotingException ex) { return ex.Code; }
        }

        var results = await Task.WhenAll(Task.Run(() => CastVote(1)), Task.Run(() => CastVote(2)));
        Assert.Contains("accepted", results);
        Assert.Contains("already_voted", results);
        await using var verification = new PortalSantaCasaDbContext(options);
        Assert.Equal(1, await verification.CipaVoters.CountAsync());
        Assert.Equal(1, await verification.CipaCandidates.SumAsync(c => c.VoteCount));
    }

    [Fact]
    public async Task CandidateCrudValidatesAndReplacesPhotoWithoutExposingVoteCountPublicly()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new PortalSantaCasaDbContext(new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var start = DateTimeOffset.UtcNow.AddHours(1);
        var clock = new AdjustableClock(start.AddMinutes(-10));
        db.CipaElections.Add(Election(1, start, start.AddHours(1)));
        await db.SaveChangesAsync();
        var service = new CipaVotingService(db, new EmployeeDirectory(), clock);
        using var firstImage = new MemoryStream(Convert.FromHexString("89504E470D0A1A0A"));
        using var secondImage = new MemoryStream(Convert.FromHexString("FFD8FF"));
        var photos = new List<string>();
        try
        {
            var candidate = await service.CreateAsync(1, new CipaCandidateInputDto
            {
                Name = "Nome", Position = "Cargo", Photo = Image(firstImage, "foto.png", "image/png")
            }, default);
            photos.Add(candidate.PhotoUrl);
            Assert.True(File.Exists(candidate.PhotoUrl));
            Assert.Equal(candidate.Id, (await service.GetAdminCandidatesAsync(1, default)).Single().Id);
            Assert.DoesNotContain(typeof(CipaCandidateDto).GetProperties(), property => property.Name == nameof(CipaCandidate.VoteCount));

            var updated = await service.UpdateAsync(1, candidate.Id, new CipaCandidateInputDto
            {
                Name = "Nome atualizado", Position = "Cargo", Photo = Image(secondImage, "foto.jpg", "image/jpeg")
            }, default);
            Assert.NotNull(updated);
            photos.Add(updated.PhotoUrl);
            Assert.False(File.Exists(candidate.PhotoUrl));
            Assert.True(File.Exists(updated.PhotoUrl));
            Assert.True(await service.DeleteAsync(1, candidate.Id, default));
            Assert.False(File.Exists(updated.PhotoUrl));
        }
        finally
        {
            foreach (var photo in photos) UploadStorage.DeleteIfExists(photo, "Cipa");
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(60)]
    public async Task CandidateListCannotChangeFromTheStartEvenWithoutVotes(int minutesAfterStart)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new PortalSantaCasaDbContext(new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var start = new DateTimeOffset(2026, 12, 22, 13, 0, 0, TimeSpan.Zero);
        db.CipaElections.Add(Election(1, start, start.AddHours(1)));
        db.CipaCandidates.Add(Candidate(1));
        await db.SaveChangesAsync();
        var service = new CipaVotingService(db, new EmployeeDirectory(), new AdjustableClock(start.AddMinutes(minutesAfterStart)));
        using var photo = new MemoryStream(Convert.FromHexString("89504E470D0A1A0A"));
        var input = new CipaCandidateInputDto { Name = "Novo candidato", Position = "Cargo", Photo = Image(photo, "foto.png", "image/png") };

        Assert.Equal("candidate_list_locked", (await Assert.ThrowsAsync<CipaVotingException>(() => service.CreateAsync(1, input, default))).Code);
        Assert.Equal("candidate_list_locked", (await Assert.ThrowsAsync<CipaVotingException>(() => service.DeleteAsync(1, 1, default))).Code);
        Assert.Single(await db.CipaCandidates.ToListAsync());
        Assert.Empty(await db.CipaVoters.ToListAsync());

        var updated = await service.UpdateAsync(1, 1, new CipaCandidateInputDto { Name = "Nome corrigido", Position = "Cargo" }, default);
        Assert.Equal("Nome corrigido", updated!.Name);
    }

    [Fact]
    public async Task StartedElectionCannotBeRescheduledToUnlockCandidateList()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new PortalSantaCasaDbContext(new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var start = new DateTimeOffset(2026, 12, 22, 13, 0, 0, TimeSpan.Zero);
        db.CipaElections.Add(Election(1, start, start.AddHours(1)));
        await db.SaveChangesAsync();
        var service = new CipaVotingService(db, new EmployeeDirectory(), new AdjustableClock(start.AddHours(2)));
        Assert.Equal("election_started", (await Assert.ThrowsAsync<CipaVotingException>(() => service.SaveElectionAsync(1, Period("2026-12-23T10:00", "2026-12-23T11:00"), default))).Code);
        Assert.Equal(start.UtcDateTime, (await db.CipaElections.SingleAsync()).StartsAtUtc);
    }

    [Fact]
    public async Task AvailabilityAndVoteAreScopedToEditionAndItsExactWindow()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new PortalSantaCasaDbContext(new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var start = new DateTimeOffset(2026, 12, 22, 13, 0, 0, TimeSpan.Zero);
        var clock = new AdjustableClock(start.AddSeconds(-1));
        db.CipaElections.AddRange(Election(1, start, start.AddHours(1)), Election(2, start.AddHours(1), start.AddHours(2)));
        db.CipaCandidates.AddRange(Candidate(1), Candidate(2, 2));
        await db.SaveChangesAsync();
        var service = new CipaVotingService(db, new EmployeeDirectory(), clock);

        var availability = await service.GetAvailabilityAsync(default);
        Assert.Null(availability.Election);
        Assert.Equal(start.UtcDateTime, availability.NextChangeAt);
        Assert.Equal("election_closed", (await Assert.ThrowsAsync<CipaVotingException>(() => service.IdentifyAsync(1, "12", default))).Code);

        clock.Current = start;
        Assert.Equal(1, (await service.GetAvailabilityAsync(default)).Election!.Id);
        Assert.Single(await service.GetCandidatesAsync(1, default));
        Assert.Equal("candidate_not_found", (await Assert.ThrowsAsync<CipaVotingException>(() => service.VoteAsync(new CipaVoteDto { ElectionId = 1, CandidateId = 2, Chapa = "12" }, default))).Code);
        Assert.Empty(await db.CipaVoters.ToListAsync());
        await service.VoteAsync(new CipaVoteDto { ElectionId = 1, CandidateId = 1, Chapa = "12" }, default);

        clock.Current = start.AddHours(1);
        Assert.Equal(2, (await service.GetAvailabilityAsync(default)).Election!.Id);
        Assert.Equal("election_closed", (await Assert.ThrowsAsync<CipaVotingException>(() => service.GetCandidatesAsync(1, default))).Code);
        Assert.Equal("election_closed", (await Assert.ThrowsAsync<CipaVotingException>(() => service.VoteAsync(new CipaVoteDto { ElectionId = 1, CandidateId = 1, Chapa = "12" }, default))).Code);
        await service.VoteAsync(new CipaVoteDto { ElectionId = 2, CandidateId = 2, Chapa = "12" }, default);
        Assert.Equal(2, await db.CipaVoters.CountAsync());
        Assert.Equal(new[] { 1, 1 }, await db.CipaCandidates.AsNoTracking().OrderBy(c => c.Id).Select(c => c.VoteCount).ToArrayAsync());
        Assert.Equal(new[] { 1, 1 }, (await service.GetAdminElectionsAsync(default)).Select(e => e.VoteCount));

        clock.Current = start.AddHours(2);
        Assert.Null((await service.GetAvailabilityAsync(default)).Election);
    }

    [Fact]
    public async Task SchedulingRejectsOverlappingWindowsAndConvertsBrasiliaTime()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new PortalSantaCasaDbContext(new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var service = new CipaVotingService(db, new EmployeeDirectory());
        var first = await service.SaveElectionAsync(null, Period("2026-12-22T10:00", "2026-12-22T11:00"), default);
        Assert.NotNull(first);
        Assert.Equal(new DateTime(2026, 12, 22, 13, 0, 0, DateTimeKind.Utc), first.StartsAtUtc);
        Assert.Equal("election_overlap", (await Assert.ThrowsAsync<CipaVotingException>(() => service.SaveElectionAsync(null, Period("2026-12-22T10:30", "2026-12-22T12:00"), default))).Code);
        var adjacent = await service.SaveElectionAsync(null, Period("2026-12-22T11:00", "2026-12-22T12:00"), default);
        Assert.NotNull(adjacent);
        Assert.Equal("election_overlap", (await Assert.ThrowsAsync<CipaVotingException>(() => service.SaveElectionAsync(adjacent.Id, Period("2026-12-22T10:59", "2026-12-22T12:00"), default))).Code);
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveElectionAsync(null, Period("2026-12-22T12:00", "2026-12-22T12:00"), default));
        Assert.Equal(2, await db.CipaElections.CountAsync());
    }

    [Fact]
    public async Task ElectionClosesDuringEmployeeLookupWithoutConsumingTheVote()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new PortalSantaCasaDbContext(new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var start = new DateTimeOffset(2026, 12, 22, 13, 0, 0, TimeSpan.Zero);
        var clock = new AdjustableClock(start);
        db.CipaElections.Add(Election(1, start, start.AddMinutes(1)));
        db.CipaCandidates.Add(Candidate(1));
        await db.SaveChangesAsync();
        var service = new CipaVotingService(db, new EmployeeDirectory(() => clock.Current = start.AddMinutes(1)), clock);
        Assert.Equal("election_closed", (await Assert.ThrowsAsync<CipaVotingException>(() => service.VoteAsync(new CipaVoteDto { ElectionId = 1, Chapa = "12", CandidateId = 1 }, default))).Code);
        Assert.Empty(await db.CipaVoters.ToListAsync());
        Assert.Equal(0, await db.CipaCandidates.SumAsync(c => c.VoteCount));
    }

    [Fact]
    public async Task ConcurrentSchedulingCannotOpenTwoOverlappingElections()
    {
        var connectionString = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keeper = new SqliteConnection(connectionString);
        await keeper.OpenAsync();
        var options = new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connectionString).Options;
        await using (var db = new PortalSantaCasaDbContext(options)) await db.Database.EnsureCreatedAsync();

        async Task<string> Schedule()
        {
            await using var db = new PortalSantaCasaDbContext(options);
            try
            {
                await new CipaVotingService(db, new EmployeeDirectory()).SaveElectionAsync(null, Period("2026-12-22T10:00", "2026-12-22T11:00"), default);
                return "accepted";
            }
            catch (CipaVotingException ex) { return ex.Code; }
        }

        var results = await Task.WhenAll(Task.Run(Schedule), Task.Run(Schedule));
        Assert.Contains("accepted", results);
        Assert.Contains("election_overlap", results);
        await using var verification = new PortalSantaCasaDbContext(options);
        Assert.Equal(1, await verification.CipaElections.CountAsync());
    }

    [Fact]
    public void MySqlMigrationBackfillsLegacyVotesAndChangesPrimaryKeyBeforeAddingForeignKey()
    {
        using var db = new PortalSantaCasaDbContext(new DbContextOptionsBuilder<PortalSantaCasaDbContext>()
            .UseMySQL("Server=localhost;Database=cipa_migration_test;User Id=test;Password=test").Options);
        var sql = db.GetService<IMigrator>().GenerateScript("20261222192141_AddSipatVoting", "20261222194349_GroupSipatElections");
        var backfill = sql.IndexOf("UPDATE sipat_voters SET ElectionId = 1", StringComparison.Ordinal);
        var compositeKey = sql.IndexOf("ALTER TABLE sipat_voters DROP PRIMARY KEY, ADD PRIMARY KEY (ElectionId, Chapa)", StringComparison.Ordinal);
        var foreignKey = sql.IndexOf("FK_sipat_voters_sipat_elections_ElectionId", StringComparison.Ordinal);
        Assert.True(backfill >= 0 && compositeKey > backfill && foreignKey > compositeKey);
    }

    [Fact]
    public void MySqlMigrationRenamesTheExistingTablesWithoutRecreatingThem()
    {
        using var db = new PortalSantaCasaDbContext(new DbContextOptionsBuilder<PortalSantaCasaDbContext>()
            .UseMySQL("Server=localhost;Database=cipa_migration_test;User Id=test;Password=test").Options);
        var migrator = db.GetService<IMigrator>();
        var sql = migrator.GenerateScript("20261222194349_GroupSipatElections", "20261223182241_RenameCipaVoting");
        Assert.Contains("REGEXP_REPLACE(Title, 'sipat', 'CIPA'", sql);
        Assert.Contains("RENAME TABLE sipat_elections TO cipa_elections", sql);
        Assert.Contains("sipat_candidates TO cipa_candidates", sql);
        Assert.Contains("sipat_voters TO cipa_voters", sql);
        Assert.DoesNotContain("DROP TABLE", sql);
        Assert.DoesNotContain("CREATE TABLE", sql);
        Assert.Contains("RENAME TABLE cipa_elections TO sipat_elections", migrator.GenerateScript("20261223182241_RenameCipaVoting", "20261222194349_GroupSipatElections"));
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task LegacyElectionTitleAndPhotoRemainUsableAfterTheRename()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new PortalSantaCasaDbContext(new DbContextOptionsBuilder<PortalSantaCasaDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var election = OpenElection();
        election.Title = "Sipat 2026";
        var candidate = Candidate(1);
        candidate.PhotoUrl = $"Uploads/Sipat/{Guid.NewGuid():N}.png";
        Directory.CreateDirectory(Path.GetDirectoryName(candidate.PhotoUrl)!);
        await File.WriteAllBytesAsync(candidate.PhotoUrl, [1]);
        try
        {
            db.CipaElections.Add(election);
            db.CipaCandidates.Add(candidate);
            await db.SaveChangesAsync();
            var service = new CipaVotingService(db, new EmployeeDirectory());
            Assert.Equal("CIPA 2026", (await service.GetAvailabilityAsync(default)).Election!.Title);
            Assert.Equal("CIPA 2026", (await service.GetAdminElectionsAsync(default)).Single().Title);
            Assert.Equal("CIPA 2026", (await service.GetVoterHistoryAsync(1, default))!.Election.Title);
            Assert.Equal(candidate.PhotoUrl, (await service.GetCandidatesAsync(1, default)).Single().PhotoUrl);
            Assert.True(await service.DeleteElectionAsync(1, default));
            Assert.False(File.Exists(candidate.PhotoUrl));
        }
        finally
        {
            UploadStorage.DeleteIfExists(candidate.PhotoUrl, "Sipat");
        }
    }

    private static FormFile Image(MemoryStream stream, string filename, string mime) => new(stream, 0, stream.Length, "photo", filename)
    {
        Headers = new HeaderDictionary(), ContentType = mime
    };

    private static CipaCandidate Candidate(int id, int electionId = 1) => new() { Id = id, ElectionId = electionId, Name = $"Candidato {id}", Position = "Cargo", PhotoUrl = $"Uploads/Cipa/{id}.png" };
    private static CipaElection OpenElection() => Election(1, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1));
    private static CipaElection Election(int id, DateTimeOffset start, DateTimeOffset end) => new() { Id = id, Title = $"CIPA {id}", StartsAtUtc = start.UtcDateTime, EndsAtUtc = end.UtcDateTime };
    private static CipaElectionInputDto Period(string start, string end) => new() { Title = "CIPA", StartsAt = start, EndsAt = end };

    private sealed class AdjustableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Current { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Current;
    }

    private sealed class EmployeeDirectory(Action? onLookup = null, bool batchUnavailable = false) : IEmployeeDirectory
    {
        public IReadOnlyCollection<string>? LastBatch { get; private set; }

        public Task<EmployeeIdentityDto?> FindAsync(string chapa, CancellationToken cancellationToken = default)
        {
            onLookup?.Invoke();
            return Task.FromResult<EmployeeIdentityDto?>(chapa is "12" or "00012" ? new("00012", "Colaborador", "Setor") : null);
        }

        public Task<IReadOnlyDictionary<string, EmployeeIdentityDto>> FindManyAsync(IReadOnlyCollection<string> chapas, CancellationToken cancellationToken = default)
        {
            LastBatch = chapas.ToArray();
            if (batchUnavailable) throw new EmployeeDirectoryUnavailableException();
            IReadOnlyDictionary<string, EmployeeIdentityDto> result = chapas.Contains("00012")
                ? new Dictionary<string, EmployeeIdentityDto> { ["00012"] = new("00012", "Colaborador", "Setor") }
                : new Dictionary<string, EmployeeIdentityDto>();
            return Task.FromResult(result);
        }
    }
}
