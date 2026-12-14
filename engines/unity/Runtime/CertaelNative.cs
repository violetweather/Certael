using System;
using System.Runtime.InteropServices;

namespace Certael.Unity
{
internal static class CertaelNative
{
    internal const uint AbiVersion = 1;
#if UNITY_IOS && !UNITY_EDITOR
    // iOS links the native runtime statically into the app binary.
    private const string Library = "__Internal";
#else
    private const string Library = "certael_c_api";
#endif

    [StructLayout(LayoutKind.Sequential)] internal struct BytesView { internal IntPtr Data; internal nuint Length; }
    [StructLayout(LayoutKind.Sequential)] internal struct StringView { internal IntPtr Data; internal nuint Length; }
    [StructLayout(LayoutKind.Sequential)] internal struct SessionBinding
    {
        internal nuint StructSize; internal uint AbiVersion;
        internal StringView SessionId, GameId, EnvironmentId, MatchId, BuildId;
        internal long NowUnix, ExpiresAtUnix; internal BytesView BindingDigest; internal ulong InitialSequence;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct ActionRequest
    {
        internal nuint StructSize; internal uint AbiVersion;
        internal StringView ActionType, RequestSchema; internal uint SchemaVersion;
        internal long NowUnix, ClientMonotonicMicros; internal BytesView Payload;
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Result certael_client_create(out IntPtr client);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Result certael_client_public_key(IntPtr client, byte[] output, nuint length);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Result certael_client_sign_redemption(IntPtr client, byte[] ticketId,
        nuint ticketIdLength, byte[] challenge, nuint challengeLength, byte[] signature, nuint signatureLength);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Result certael_client_activate_session(IntPtr client, ref SessionBinding binding);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Result certael_client_authorize_action_v1(IntPtr client, ref ActionRequest request,
        byte[] output, nuint outputCapacity, out nuint outputLength);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void certael_client_destroy(IntPtr client);

    [StructLayout(LayoutKind.Sequential)] internal struct VerifiedSession
    {
        internal nuint StructSize; internal uint AbiVersion;
        internal StringView ExpectedSessionId; internal BytesView ExpectedBindingDigest;
        internal BytesView EphemeralPublicKey; internal uint ProtocolMinimum, ProtocolMaximum;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct VerifiedAction
    {
        internal nuint StructSize; internal uint AbiVersion; internal ulong Sequence;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] internal byte[] ActionId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] internal byte[] ActionDigest;
        internal uint SchemaVersion; internal long ClientMonotonicMicros; internal nuint PayloadLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 129)] internal byte[] ActionType;
        internal nuint ActionTypeLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 129)] internal byte[] RequestSchema;
        internal nuint RequestSchemaLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] internal byte[] PreviousActionDigest;

        internal static VerifiedAction Create() => new VerifiedAction
        {
            StructSize = (nuint)Marshal.SizeOf<VerifiedAction>(), AbiVersion = CertaelNative.AbiVersion,
            Sequence = 0, ActionId = new byte[16], ActionDigest = new byte[32], SchemaVersion = 0,
            ClientMonotonicMicros = 0, PayloadLength = 0, ActionType = new byte[129], ActionTypeLength = 0,
            RequestSchema = new byte[129], RequestSchemaLength = 0, PreviousActionDigest = new byte[32]
        };
    }

    /// <summary>Server-side envelope verification; used by dedicated servers built with Unity.</summary>
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Result certael_server_verify_action_v1(ref VerifiedSession session,
        byte[] envelope, nuint envelopeLength, byte[] payloadOutput, nuint payloadCapacity,
        ref VerifiedAction result);

    internal enum Result
    {
        Ok, InvalidArgument, SessionInactive, SessionExpired, PayloadTooLarge,
        BufferTooSmall, InvalidEnvelope, InvalidProof, InternalError = 255
    }
}
}
