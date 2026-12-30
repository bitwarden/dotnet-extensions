using Bitwarden.Server.Sdk.CryptoPrimitives;

namespace Bitwarden.Server.Sdk.Idempotency.Abstractions.Tests;

public sealed class IdempotentOperationTests
{
    private const string Address = "https://callee/api/v1/things";

    private const string ServiceName = "test-service";

    private static readonly KeyValuePair<string, string>[] NoContext = [];

    // A test secret, 32 bytes of 0x01, which the golden vectors below are computed with.
    private static readonly IdempotencySecret Secret = new(new CacheSecret(Enumerable.Repeat((byte)1, CacheSecret.Length).ToArray()), ServiceName);

    private static readonly IdempotencySecret Development = new(CacheSecret.Development, ServiceName);

    [Fact]
    public void OutsideAnOperation_NothingIsDerived()
    {
        Assert.Null(IdempotentOperation.Current);
        Assert.Null(IdempotentOperation.KeyForWrite("POST", Address, "{}"u8, NoContext));
        Assert.Null(IdempotentOperation.DeriveId("purpose"));
    }

    // A run again from the start sends the same keys and names the same things.
    [Fact]
    public void ARunAgain_DerivesTheSameKeysAndIds()
    {
        static (string?[] Keys, Guid? Id) Run()
        {
            using var operation = IdempotentOperation.Begin("operation-1", Secret);
            return (
                [
                    IdempotentOperation.KeyForWrite("POST", Address, "{\"a\":1}"u8, NoContext),
                    IdempotentOperation.KeyForWrite("POST", Address, "{\"a\":1}"u8, NoContext),
                    IdempotentOperation.KeyForWrite("DELETE", Address, [], NoContext),
                ],
                IdempotentOperation.DeriveId("mail"));
        }

        var first = Run();
        var again = Run();

        Assert.Equal(first.Keys, again.Keys);
        Assert.Equal(3, first.Keys.Distinct().Count());
        Assert.Equal(first.Id, again.Id);
        Assert.Null(IdempotentOperation.Current);
    }

    // Writes to one address with different bodies keep their own keys whatever order a run makes them in, so a run
    // that reads its work in another order still repeats each write's key.
    [Fact]
    public void WritesToOneAddress_KeyedByTheirBodies_NotTheirOrder()
    {
        string?[] Run(params string[] bodies)
        {
            using var operation = IdempotentOperation.Begin("operation-1", Secret);
            return [.. bodies.Select(body => IdempotentOperation.KeyForWrite("POST", Address, System.Text.Encoding.UTF8.GetBytes(body), NoContext))];
        }

        var first = Run("a", "b");
        var swapped = Run("b", "a");

        Assert.Equal(first[0], swapped[1]);
        Assert.Equal(first[1], swapped[0]);
    }

    // A write whose body differs from the first run's is a new write with a key of its own, never refused for differing.
    [Fact]
    public void AWriteWithAnotherBody_GetsAnotherKey()
    {
        string? Run(string body)
        {
            using var operation = IdempotentOperation.Begin("operation-1", Secret);
            return IdempotentOperation.KeyForWrite("PUT", Address, System.Text.Encoding.UTF8.GetBytes(body), NoContext);
        }

        Assert.NotEqual(Run("one"), Run("two"));
    }

    [Fact]
    public void AnotherOperation_DerivesOtherKeysAndIds()
    {
        (string? Key, Guid? Id) Run(string key)
        {
            using var operation = IdempotentOperation.Begin(key, Secret);
            return (IdempotentOperation.KeyForWrite("POST", Address, [], NoContext), IdempotentOperation.DeriveId("mail"));
        }

        var one = Run("operation-1");
        var two = Run("operation-2");

        Assert.NotEqual(one.Key, two.Key);
        Assert.NotEqual(one.Id, two.Id);
    }

    [Fact]
    public void DeriveId_IsAVersion8Uuid_OnePerAsk()
    {
        using var operation = IdempotentOperation.Begin("operation-1", Secret);

        var first = IdempotentOperation.DeriveId("mail")!.Value;
        var second = IdempotentOperation.DeriveId("mail")!.Value;
        var other = IdempotentOperation.DeriveId("other")!.Value;

        Assert.Equal(8, first.Version);
        Assert.Equal('8', first.ToString()[14]);
        Assert.Contains(first.ToString()[19], "89ab");
        Assert.Equal(3, new[] { first, second, other }.Distinct().Count());
    }

    [Fact]
    public void Begin_Nested_RestoresTheOuterOperation()
    {
        using (IdempotentOperation.Begin("outer", Secret))
        {
            using (IdempotentOperation.Begin("inner", Secret))
            {
                Assert.Equal("inner", IdempotentOperation.Current);
            }

            Assert.Equal("outer", IdempotentOperation.Current);
        }

        Assert.Null(IdempotentOperation.Current);
    }

    // Ended out of order (the outer first), an operation that has ended is never current again.
    [Fact]
    public void Begin_EndedOutOfOrder_NeverBringsBackAnEndedOperation()
    {
        var outer = IdempotentOperation.Begin("outer-op", Secret);
        var inner = IdempotentOperation.Begin("inner-op", Secret);

        outer.Dispose();
        inner.Dispose();

        Assert.Null(IdempotentOperation.Current);
        Assert.Null(IdempotentOperation.KeyForWrite("POST", Address, [], NoContext));
        Assert.Null(IdempotentOperation.DeriveId("mail"));
    }

    // Ending an operation twice restores the outer one only once, so an operation begun since stays current.
    [Fact]
    public void Begin_EndedTwice_RestoresTheOuterOnlyOnce()
    {
        using var outer = IdempotentOperation.Begin("outer-op", Secret);
        var inner = IdempotentOperation.Begin("inner-op", Secret);
        inner.Dispose();

        using var next = IdempotentOperation.Begin("next-op", Secret);
        inner.Dispose();

        Assert.Equal("next-op", IdempotentOperation.Current);
    }

    // An operation ended out of order leaves alone one begun since: ending the one it was begun inside skips past it.
    [Fact]
    public void Begin_EndedOutOfOrder_KeepsAnOperationBegunSince()
    {
        var a = IdempotentOperation.Begin("a", Secret);
        var b = IdempotentOperation.Begin("b", Secret);
        a.Dispose();
        using var c = IdempotentOperation.Begin("c", Secret);

        b.Dispose();

        Assert.Equal("c", IdempotentOperation.Current);
    }

    // Ending inner operations out of order brings back the nearest outer one that is still running.
    [Fact]
    public void Begin_InnerOperationsEndedOutOfOrder_RestoreTheOuterOne()
    {
        using var outer = IdempotentOperation.Begin("outer-op", Secret);
        var first = IdempotentOperation.Begin("first-op", Secret);
        var second = IdempotentOperation.Begin("second-op", Secret);

        first.Dispose();
        Assert.Equal("second-op", IdempotentOperation.Current);

        second.Dispose();
        Assert.Equal("outer-op", IdempotentOperation.Current);
    }

    [Fact]
    public void Begin_ANullSecret_IsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => IdempotentOperation.Begin("operation-1", null!));
    }

    [Fact]
    public void Begin_AKeyOfTheMaximumLength_Begins()
    {
        using var operation = IdempotentOperation.Begin(new string('k', IdempotentOperation.MaximumKeyLength), Secret);

        Assert.Equal(IdempotentOperation.MaximumKeyLength, IdempotentOperation.Current?.Length);
    }

    // Longer than an operation key may be, though still a valid idempotency key.
    [Theory]
    [InlineData(IdempotentOperation.MaximumKeyLength + 1)]
    [InlineData(IdempotencyKeys.MaximumLength)]
    public void Begin_AKeyLongerThanTheMaximum_IsRefused(int length)
    {
        Assert.Throws<ArgumentException>(() => IdempotentOperation.Begin(new string('k', length), Secret));
    }

    [Theory]
    [InlineData("")]
    [InlineData("has a space")]
    [InlineData("naïve")]
    public void Begin_AKeyThatIsNotVisibleAscii_IsRefused(string key)
    {
        Assert.Throws<ArgumentException>(() => IdempotentOperation.Begin(key, Secret));
    }

    [Fact]
    public void ForMessage_IsTheHandlerAndTheEnvelope()
    {
        var envelope = Guid.NewGuid();

        Assert.Equal($"msg:Some.Handler:{envelope}", IdempotentOperation.ForMessage("Some.Handler", envelope));
    }

    [Fact]
    public void ForMessage_ALongName_IsShortenedToItsHash_AndStillBegins()
    {
        var envelope = Guid.NewGuid();
        var name = new string('h', 300);

        var key = IdempotentOperation.ForMessage(name, envelope);

        Assert.True(key.Length <= IdempotentOperation.MaximumKeyLength);
        Assert.EndsWith($":{envelope}", key, StringComparison.Ordinal);
        Assert.Equal(key, IdempotentOperation.ForMessage(name, envelope));
        using var operation = IdempotentOperation.Begin(key, Secret);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void ForMessage_ABlankName_IsRefused(string? handler)
    {
        Assert.ThrowsAny<ArgumentException>(() => IdempotentOperation.ForMessage(handler!, Guid.NewGuid()));
    }

    [Fact]
    public void ForMessage_AStringIdentifier_IsTheHandlerAndTheIdentifier()
    {
        Assert.Equal("msg:Some.Handler:device-1.0192", IdempotentOperation.ForMessage("Some.Handler", "device-1.0192"));
    }

    [Fact]
    public void ForMessage_AGuidsStringIdentifier_IsTheGuidsKey()
    {
        var envelope = Guid.CreateVersion7();

        Assert.Equal(
            IdempotentOperation.ForMessage("Some.Handler", envelope),
            IdempotentOperation.ForMessage("Some.Handler", envelope.ToString()));
        Assert.Equal(
            IdempotentOperation.ForMessage(new string('h', 300), envelope),
            IdempotentOperation.ForMessage(new string('h', 300), envelope.ToString()));
    }

    [Fact]
    public void ForMessage_TheLongestIdentifierWithALongName_StillBegins()
    {
        var key = IdempotentOperation.ForMessage(new string('h', 300), new string('m', IdempotentOperation.MaximumMessageIdLength));

        Assert.True(key.Length <= IdempotentOperation.MaximumKeyLength);
        using var operation = IdempotentOperation.Begin(key, Secret);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("café")]
    public void ForMessage_AnIdentifierBlankOrNotAscii_IsRefused(string? messageId)
    {
        Assert.ThrowsAny<ArgumentException>(() => IdempotentOperation.ForMessage("Some.Handler", messageId!));
    }

    // Any identifier a message broker allows is taken: one with a space or a control character is shortened to its hash.
    [Theory]
    [InlineData("a message", "msg:Some.Handler:f53c09ca39717a45c62d9aca8f8113eddbfd5f81dcab0b33b1c1834075225e68")]
    public void ForMessage_AnIdentifierThatIsAsciiButNotVisible_IsShortenedToItsHash(string messageId, string expected)
    {
        Assert.Equal(expected, IdempotentOperation.ForMessage("Some.Handler", messageId));
        Assert.NotEqual(expected, IdempotentOperation.ForMessage("Some.Handler", "a\tmessage"));
    }

    [Fact]
    public void ForMessage_AnIdentifierTooLong_IsRefused()
    {
        Assert.Throws<ArgumentException>(() =>
            IdempotentOperation.ForMessage("Some.Handler", new string('m', IdempotentOperation.MaximumMessageIdLength + 1)));
    }

    // Unnamed jobs would otherwise share one key per occurrence, and replay each other's writes.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void ForJob_ABlankName_IsRefused(string? job)
    {
        Assert.ThrowsAny<ArgumentException>(() => IdempotentOperation.ForJob(job!, DateTimeOffset.UnixEpoch));
    }

    // A message's key and a job's never match, and only the identifier or the due time can hold a colon, so a key reads
    // back one way.
    [Fact]
    public void ForMessageAndForJob_NeverShareAKey()
    {
        var dueAt = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000);

        Assert.NotEqual(IdempotentOperation.ForJob("purge", dueAt), IdempotentOperation.ForMessage("purge", "1700000000000"));
        Assert.Equal("msg:Some.Handler:a:b", IdempotentOperation.ForMessage("Some.Handler", "a:b"));
    }

    [Fact]
    public void ForMessageAndForJob_ANameWithAColon_IsRefused()
    {
        Assert.Equal("handler", Assert.Throws<ArgumentException>(() => IdempotentOperation.ForMessage("A:B", Guid.NewGuid())).ParamName);
        Assert.Equal("handler", Assert.Throws<ArgumentException>(() => IdempotentOperation.ForMessage("A:B", "c")).ParamName);
        Assert.Equal("job", Assert.Throws<ArgumentException>(() => IdempotentOperation.ForJob("a:b", DateTimeOffset.UnixEpoch)).ParamName);
    }

    [Fact]
    public void ForJob_IsTheJobAndTheOccurrence()
    {
        var dueAt = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000);

        Assert.Equal("job:purge:1700000000000", IdempotentOperation.ForJob("purge", dueAt));
        Assert.NotEqual(IdempotentOperation.ForJob("purge", dueAt), IdempotentOperation.ForJob("purge", dueAt.AddDays(1)));
    }

    [Fact]
    public void KeyForWrite_ANullMethodOrAddress_IsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => IdempotentOperation.KeyForWrite(null!, Address, [], NoContext));
        Assert.Throws<ArgumentNullException>(() => IdempotentOperation.KeyForWrite("POST", null!, [], NoContext));
    }

    // A field that holds a newline can't pass for two fields: each is its own element of the tuple. Each write is the
    // first of its operation, so only the fields tell the keys apart.
    [Fact]
    public void KeyForWrite_AMethodAndAddressAreNeverAmbiguous()
    {
        string? Run(string method, string address)
        {
            using var operation = IdempotentOperation.Begin("operation-1", Secret);
            return IdempotentOperation.KeyForWrite(method, address, [], NoContext);
        }

        Assert.NotEqual(Run("POST", "https://callee/a\nhttps://callee/b"), Run("POST\nhttps://callee/a", "https://callee/b"));
    }

    // Identical writes are counted by their fields, never by a joined string, so a write whose fields join to the same
    // text as an earlier write's is still the first of its kind.
    [Fact]
    public void KeyForWrite_CountsIdenticalWritesByTheirFields()
    {
        string? Run(bool first)
        {
            using var operation = IdempotentOperation.Begin("operation-1", Secret);
            if (first)
            {
                IdempotentOperation.KeyForWrite("POST", "https://callee/a\nhttps://callee/b", [], NoContext);
            }

            return IdempotentOperation.KeyForWrite("POST\nhttps://callee/a", "https://callee/b", [], NoContext);
        }

        Assert.Equal(Run(first: false), Run(first: true));
    }

    // Golden vectors computed outside .NET, so a change that derives a different key for the same write fails here: a
    // run after an upgrade that derives other keys does its writes twice. CacheKey is HMAC-SHA-256 over each parameter
    // preceded by its type and length; computed with Python's hmac:
    //
    //   import hashlib, hmac, struct, uuid
    //
    //   def derive(secret, *params):
    //       typed = [(1, p.encode()) if isinstance(p, str) else (2, p) for p in params]
    //       data = b"".join(bytes([t]) + struct.pack(">Q", len(b)) + b for t, b in typed)
    //       return hmac.new(secret, data, hashlib.sha256).digest()
    //
    //   def write_key(secret, service, op, method, address, body, ordinal, context=()):
    //       headers = [f"{k}:{v}" for k, v in sorted((k.lower(), v) for k, v in context)]
    //       return derive(secret, "bitwarden.idempotency.write-key.v2", service, op, method, address,
    //                     body, str(ordinal), *headers).hex()
    //
    //   def derive_id(secret, service, op, purpose, ordinal, subject=None):
    //       b = bytearray(derive(secret, "bitwarden.idempotency.derived-id.v1", service, op, purpose, str(ordinal),
    //                            *([subject] if subject else []))[:16])
    //       b[6] = (b[6] & 0x0F) | 0x80
    //       b[8] = (b[8] & 0x3F) | 0x80
    //       return uuid.UUID(bytes=bytes(b))
    //
    //   write_key(bytes([1]) * 32, "test-service", "operation-1", "POST", "https://callee/api/v1/things", b'{"a":1}', 0)
    [Fact]
    public void KeyForWrite_MatchesTheGoldenVectors()
    {
        using var operation = IdempotentOperation.Begin("operation-1", Secret);

        Assert.Equal(
            "f01e01df47deec2307e310f3b365cbee61205c53a2c622bcf22801399f834fae",
            IdempotentOperation.KeyForWrite("POST", Address, "{\"a\":1}"u8, NoContext));
        Assert.Equal(
            "f205df5e243bd62c0c1aaa35c4c9f964b025a84b531f3376f7107e6003a7a9d8",
            IdempotentOperation.KeyForWrite("POST", Address, "{\"a\":1}"u8, NoContext));
        Assert.Equal(
            "6ad9dfb84f914243a434d5ab3e76929a2274a1164a4a146c4ea4498f5e975896",
            IdempotentOperation.KeyForWrite("DELETE", Address, [], NoContext));
    }

    private static readonly KeyValuePair<string, string>[] UserA =
    [
        new("Bitwarden-User", "b0000000-0000-4000-8000-000000000001"),
        new("Bitwarden-Organization", "a0000000-0000-4000-8000-000000000001"),
    ];

    private static readonly KeyValuePair<string, string>[] UserB =
    [
        new("Bitwarden-User", "b0000000-0000-4000-8000-000000000002"),
        new("Bitwarden-Organization", "a0000000-0000-4000-8000-000000000001"),
    ];

    // Identical writes for different users keep their keys whichever order a run makes them in, so a run again can't
    // be answered with another user's write.
    [Fact]
    public void KeyForWrite_IdenticalWritesForDifferentUsers_KeepTheirKeysInEitherOrder()
    {
        static (string? A, string? B) Run(bool aFirst)
        {
            using var operation = IdempotentOperation.Begin("operation-1", Secret);
            if (aFirst)
            {
                var a = IdempotentOperation.KeyForWrite("POST", Address, "{}"u8, UserA);
                return (a, IdempotentOperation.KeyForWrite("POST", Address, "{}"u8, UserB));
            }

            var b = IdempotentOperation.KeyForWrite("POST", Address, "{}"u8, UserB);
            return (IdempotentOperation.KeyForWrite("POST", Address, "{}"u8, UserA), b);
        }

        var first = Run(aFirst: true);

        Assert.NotEqual(first.A, first.B);
        Assert.Equal(first, Run(aFirst: false));
    }

    [Fact]
    public void KeyForWrite_TheContextsOrderAndNameCase_DontMatter()
    {
        static string? Key(IEnumerable<KeyValuePair<string, string>> context)
        {
            using var operation = IdempotentOperation.Begin("operation-1", Secret);
            return IdempotentOperation.KeyForWrite("POST", Address, "{}"u8, context);
        }

        Assert.Equal(Key(UserA), Key(UserA.Reverse()));
        Assert.Equal(Key(UserA), Key(UserA.Select(header => new KeyValuePair<string, string>(header.Key.ToUpperInvariant(), header.Value))));
        Assert.NotEqual(Key(UserA), Key(NoContext));
    }

    [Theory]
    [InlineData("", "value")]
    [InlineData(" ", "value")]
    [InlineData("Bitwarden:User", "value")]
    public void KeyForWrite_AContextHeaderNameBlankOrWithAColon_IsRefused(string name, string value)
    {
        using var operation = IdempotentOperation.Begin("operation-1", Secret);

        Assert.Throws<ArgumentException>(() => IdempotentOperation.KeyForWrite("POST", Address, [], [new(name, value)]));
    }

    [Fact]
    public void KeyForWrite_AContextHeaderGivenTwice_IsRefused()
    {
        using var operation = IdempotentOperation.Begin("operation-1", Secret);

        Assert.Throws<ArgumentException>(() => IdempotentOperation.KeyForWrite(
            "POST", Address, [], [new("Bitwarden-User", "a"), new("bitwarden-user", "b")]));
    }

    // Computed with write_key above and the context given.
    [Fact]
    public void KeyForWrite_WithAContext_MatchesTheGoldenVector()
    {
        using var operation = IdempotentOperation.Begin("operation-1", Secret);

        Assert.Equal(
            "d7f5da977856d9c9eb74f5c0dd668ec3e2b677d6fbf339113dd853a8c471f73f",
            IdempotentOperation.KeyForWrite("POST", Address, "{\"a\":1}"u8, UserA));
    }

    // Computed with write_key above and bytes(32), the development secret.
    [Fact]
    public void KeyForWrite_WithTheDevelopmentSecret_MatchesTheGoldenVectors()
    {
        using var operation = IdempotentOperation.Begin("operation-1", Development);

        Assert.Equal(
            "ad630523e25b9d7527262c471bb009aee3d45c424435033b73fe25a6dd47fa9e",
            IdempotentOperation.KeyForWrite("POST", Address, "{\"a\":1}"u8, NoContext));
        Assert.Equal(
            "25ec5cdb5fd04a55a8b146c566aff3855b43500176d32b586deb909286cc2f1c",
            IdempotentOperation.KeyForWrite("POST", Address, "{\"a\":1}"u8, NoContext));
        Assert.Equal(
            "be045d2a9bfab7c40a72b007e695262b986dd6b45b9d2435113612870cb25f8b",
            IdempotentOperation.KeyForWrite("DELETE", Address, [], NoContext));
    }

    // Computed with derive_id above.
    [Fact]
    public void DeriveId_MatchesTheGoldenVectors()
    {
        using var operation = IdempotentOperation.Begin("operation-1", Secret);

        Assert.Equal(Guid.Parse("990084b3-1a97-8059-9423-8e2cb9f4dab0"), IdempotentOperation.DeriveId("mail"));
        Assert.Equal(Guid.Parse("88f6ad6d-c9b8-82f1-8c28-be191748ec0b"), IdempotentOperation.DeriveId("mail"));
    }

    // Identifiers for different subjects keep their values whichever order a run asks for them in.
    [Fact]
    public void DeriveId_ForDifferentSubjects_KeepTheirIdsInEitherOrder()
    {
        const string A = "b0000000-0000-4000-8000-000000000001";
        const string B = "b0000000-0000-4000-8000-000000000002";

        static (Guid? A, Guid? B) Run(bool aFirst)
        {
            using var operation = IdempotentOperation.Begin("operation-1", Secret);
            if (aFirst)
            {
                var a = IdempotentOperation.DeriveId("welcome-mail", A);
                return (a, IdempotentOperation.DeriveId("welcome-mail", B));
            }

            var b = IdempotentOperation.DeriveId("welcome-mail", B);
            return (IdempotentOperation.DeriveId("welcome-mail", A), b);
        }

        var first = Run(aFirst: true);

        Assert.NotEqual(first.A, first.B);
        Assert.Equal(first, Run(aFirst: false));
    }

    // Computed with derive_id above and the subject given.
    [Fact]
    public void DeriveId_WithASubject_MatchesTheGoldenVector()
    {
        using var operation = IdempotentOperation.Begin("operation-1", Secret);

        Assert.Equal(
            Guid.Parse("4e266d29-f274-8699-85c2-23de59a1eb57"),
            IdempotentOperation.DeriveId("mail", "b0000000-0000-4000-8000-000000000001"));
    }

    // Computed with derive_id above and bytes(32), the development secret.
    [Fact]
    public void DeriveId_WithTheDevelopmentSecret_MatchesTheGoldenVectors()
    {
        using var operation = IdempotentOperation.Begin("operation-1", Development);

        Assert.Equal(Guid.Parse("08634cd2-208f-8166-a670-629e9157d838"), IdempotentOperation.DeriveId("mail"));
        Assert.Equal(Guid.Parse("8437025a-2f76-8723-9af0-0f12efe1a1c7"), IdempotentOperation.DeriveId("mail"));
    }

    // The secret keys every derivation: the same operation under another secret derives other keys and identifiers,
    // so only a holder of the secret can compute them from the operation's key.
    [Fact]
    public void AnotherSecret_DerivesOtherKeysAndIds()
    {
        static (string? Key, Guid? Id) Run(IdempotencySecret secret)
        {
            using var operation = IdempotentOperation.Begin("operation-1", secret);
            return (IdempotentOperation.KeyForWrite("POST", Address, "{}"u8, NoContext), IdempotentOperation.DeriveId("mail"));
        }

        var mine = Run(Secret);
        var other = Run(new IdempotencySecret(new CacheSecret(Enumerable.Repeat((byte)2, CacheSecret.Length).ToArray()), ServiceName));

        Assert.NotEqual(mine.Key, other.Key);
        Assert.NotEqual(mine.Id, other.Id);
    }

    // Two services that end up with the same secret still derive keys and identifiers of their own.
    [Fact]
    public void AnotherService_DerivesOtherKeysAndIds()
    {
        static (string? Key, Guid? Id) Run(IdempotencySecret secret)
        {
            using var operation = IdempotentOperation.Begin("operation-1", secret);
            return (IdempotentOperation.KeyForWrite("POST", Address, "{}"u8, NoContext), IdempotentOperation.DeriveId("mail"));
        }

        var mine = Run(Secret);
        var other = Run(new IdempotencySecret(Secret.Value, "other-service"));

        Assert.NotEqual(mine.Key, other.Key);
        Assert.NotEqual(mine.Id, other.Id);
    }

    // Strict UTF-8 refuses a lone surrogate rather than replacing it, which would let two texts share a key. The refusal
    // is an ArgumentException that doesn't quote the text.
    [Fact]
    public void KeyForWrite_ALoneSurrogate_IsRefused()
    {
        using var operation = IdempotentOperation.Begin("operation-1", Secret);

        var refused = Assert.Throws<ArgumentException>(() => IdempotentOperation.KeyForWrite("POST", "https://callee/\ud800", [], NoContext));
        Assert.Null(refused.InnerException);
        Assert.Throws<ArgumentException>(() => IdempotentOperation.KeyForWrite("PO\udc00ST", Address, [], NoContext));
    }

    [Fact]
    public void DeriveId_ALoneSurrogate_IsRefused()
    {
        using var operation = IdempotentOperation.Begin("operation-1", Secret);

        var refused = Assert.Throws<ArgumentException>(() => IdempotentOperation.DeriveId("mail\ud800"));
        Assert.Equal("purpose", refused.ParamName);
        Assert.Null(refused.InnerException);
    }

    [Fact]
    public void ForMessage_ALongName_MatchesTheGoldenVector()
    {
        var envelope = Guid.Parse("0b8a3c1e-5d2f-4e6a-9b7c-1d2e3f405162");

        Assert.Equal(
            "msg:7501aff06f185bd2ac47a4a687343ce3d91d52c9e5022364b36fd1b7ed6fddee:0b8a3c1e-5d2f-4e6a-9b7c-1d2e3f405162",
            IdempotentOperation.ForMessage(new string('h', 300), envelope));
    }

    // A name whose key would be over the operation key's maximum, though still a valid idempotency key, is shortened
    // too, and one just short of it is kept as it is.
    [Fact]
    public void ForMessage_ANameJustOverTheMaximum_MatchesTheGoldenVector()
    {
        var envelope = Guid.Parse("0b8a3c1e-5d2f-4e6a-9b7c-1d2e3f405162");

        Assert.Equal(
            "msg:031f14841107e114e08449dad28e000922d751460acb9dc00763623128a63ee5:0b8a3c1e-5d2f-4e6a-9b7c-1d2e3f405162",
            IdempotentOperation.ForMessage(new string('h', 160), envelope));
        Assert.Equal($"msg:{new string('h', 159)}:{envelope}", IdempotentOperation.ForMessage(new string('h', 159), envelope));
    }

    [Fact]
    public void ForMessage_ANameThatIsNotVisibleAscii_IsShortenedToItsUtf8Hash()
    {
        var envelope = Guid.Parse("0b8a3c1e-5d2f-4e6a-9b7c-1d2e3f405162");

        Assert.Equal(
            "msg:6245da155660b3cc7381fd353fa4dbda49838684fc300f11032acd7912cadbd9:0b8a3c1e-5d2f-4e6a-9b7c-1d2e3f405162",
            IdempotentOperation.ForMessage("H\u00e4ndler", envelope));
    }
}
