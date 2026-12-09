using System.Text;
using ApexPerformance.API.Services.Implementation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApexPerformance.Tests;

public class ChatEncryptionTests
{
    // Fake keys for tests only.
    private const string JwtKey = "test-jwt-signing-key-not-a-real-secret-0123456789";
    private static readonly string ConfiguredKey = Convert.ToBase64String(Enumerable.Range(1, 32).Select(x => (byte)x).ToArray());

    private static ChatEncryptionService Service(string? jwtKey = JwtKey, string? chatKey = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JWTSecretKey"] = jwtKey,
                ["ChatEncryptionKey"] = chatKey
            })
            .Build();

        return new ChatEncryptionService(configuration, NullLogger<ChatEncryptionService>.Instance);
    }

    [Fact]
    public void Message_is_decrypted_back_to_the_same_text()
    {
        var service = Service();
        var conversation = Guid.NewGuid();

        var (encrypted, keyId) = service.Encrypt("Vidimo se u 18 h 💪", conversation);

        Assert.DoesNotContain("Vidimo", encrypted);
        Assert.Equal("Vidimo se u 18 h 💪", service.Decrypt(encrypted, keyId, conversation));
    }

    [Fact]
    public void Same_text_is_encrypted_differently_every_time()
    {
        var service = Service();
        var conversation = Guid.NewGuid();

        Assert.NotEqual(service.Encrypt("Bok", conversation).EncryptedContent,
            service.Encrypt("Bok", conversation).EncryptedContent);
    }

    [Fact]
    public void Message_can_not_be_read_in_another_conversation()
    {
        var service = Service();
        var (encrypted, keyId) = service.Encrypt("Tajna", Guid.NewGuid());

        Assert.Null(service.Decrypt(encrypted, keyId, Guid.NewGuid()));
    }

    [Fact]
    public void Changed_message_is_not_decrypted()
    {
        var service = Service();
        var conversation = Guid.NewGuid();
        var (data, keyId) = service.EncryptBytes(Encoding.UTF8.GetBytes("Poruka"), conversation);

        data[^1] ^= 0x01;

        Assert.Null(service.DecryptBytes(data, keyId, conversation));
    }

    [Theory]
    [InlineData("not base64 !!")]
    [InlineData("")]
    [InlineData("AAAA")]
    public void Broken_content_returns_null_instead_of_throwing(string content)
    {
        Assert.Null(Service().Decrypt(content, "j1", Guid.NewGuid()));
    }

    [Fact]
    public void Unknown_key_id_returns_null()
    {
        var service = Service();
        var conversation = Guid.NewGuid();
        var (encrypted, _) = service.Encrypt("Bok", conversation);

        Assert.Null(service.Decrypt(encrypted, "x9", conversation));
    }

    [Fact]
    public void Without_chat_key_the_key_derived_from_the_jwt_key_is_used()
    {
        Assert.Equal("j1", Service().Encrypt("Bok", Guid.NewGuid()).KeyId);
    }

    [Fact]
    public void Configured_chat_key_is_used_for_new_messages_and_old_messages_still_open()
    {
        var conversation = Guid.NewGuid();
        var (oldMessage, oldKeyId) = Service().Encrypt("Stara poruka", conversation);

        var service = Service(chatKey: ConfiguredKey);
        var (newMessage, newKeyId) = service.Encrypt("Nova poruka", conversation);

        Assert.Equal("c1", newKeyId);
        Assert.Equal("Nova poruka", service.Decrypt(newMessage, newKeyId, conversation));
        Assert.Equal("Stara poruka", service.Decrypt(oldMessage, oldKeyId, conversation));
    }

    [Fact]
    public void Messages_open_after_a_restart_with_the_same_keys()
    {
        var conversation = Guid.NewGuid();
        var (encrypted, keyId) = Service(chatKey: ConfiguredKey).Encrypt("Bok", conversation);

        Assert.Equal("Bok", Service(chatKey: ConfiguredKey).Decrypt(encrypted, keyId, conversation));
    }

    [Fact]
    public void Chat_key_of_wrong_length_stops_the_start()
    {
        Assert.Throws<InvalidOperationException>(() => Service(chatKey: Convert.ToBase64String(new byte[16])));
    }

    [Fact]
    public void Without_any_key_the_service_can_not_be_created()
    {
        Assert.Throws<InvalidOperationException>(() => Service(jwtKey: null));
    }

    [Fact]
    public void Chat_key_alone_is_enough()
    {
        var service = Service(jwtKey: null, chatKey: ConfiguredKey);
        var conversation = Guid.NewGuid();
        var (encrypted, keyId) = service.Encrypt("Bok", conversation);

        Assert.Equal("Bok", service.Decrypt(encrypted, keyId, conversation));
    }
}
