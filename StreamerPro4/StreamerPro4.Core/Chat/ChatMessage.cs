namespace StreamerPro4.Core;

/// <summary>Una carita de Twitch dentro del texto: posición y largo en caracteres de .NET.</summary>
public sealed record ChatEmote(string Id, int Start, int Length);

public sealed record ChatMessage(string Platform, string Id, string UserId, string User, string Text, string Color,
    DateTime AtUtc, IReadOnlyList<ChatEmote> Emotes, bool Bot = false);

public enum ChatState { Connecting, Live, Retrying, NotFound, Stopped }
