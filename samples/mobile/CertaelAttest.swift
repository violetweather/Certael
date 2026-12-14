import CryptoKit
import DeviceCheck
import Foundation

/// Supply a fresh server challenge for each operation. Save the key ID in
/// app-private storage only after the server confirms enrollment.
@available(iOS 15.0, *)
enum CertaelAttest {
    enum ProofError: Error { case unsupported, invalidChallenge }

    private static func digest(_ challenge: Data) throws -> Data {
        guard DCAppAttestService.shared.isSupported else { throw ProofError.unsupported }
        guard challenge.count == 32 else { throw ProofError.invalidChallenge }
        return Data(SHA256.hash(data: challenge))
    }

    static func enroll(challenge: Data) async throws -> (String, Data) {
        let hash = try digest(challenge)
        let service = DCAppAttestService.shared
        let id = try await service.generateKey()
        return (id, try await service.attestKey(id, clientDataHash: hash))
    }

    static func assertAction(keyID: String, challenge: Data) async throws -> Data {
        let hash = try digest(challenge)
        return try await DCAppAttestService.shared.generateAssertion(keyID, clientDataHash: hash)
    }
}
