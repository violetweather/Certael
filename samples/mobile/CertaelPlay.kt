package example.certael

import android.content.Context
import com.google.android.gms.tasks.Task
import com.google.android.play.core.integrity.IntegrityManagerFactory
import com.google.android.play.core.integrity.StandardIntegrityManager

// Prepare once on a background lifecycle event. Refresh if Google invalidates the provider.
fun prepareCertael(context: Context, project: Long): Task<StandardIntegrityManager.StandardIntegrityTokenProvider> {
    val request = StandardIntegrityManager.PrepareIntegrityTokenRequest.builder()
        .setCloudProjectNumber(project).build()
    return IntegrityManagerFactory.createStandard(context.applicationContext).prepareIntegrityToken(request)
}

// The server supplies the hash for one pending action. Send token() to that server over TLS.
fun requestCertaelProof(provider: StandardIntegrityManager.StandardIntegrityTokenProvider,
                        serverHash: String): Task<StandardIntegrityManager.StandardIntegrityToken> {
    require(Regex("[A-Za-z0-9_-]{43}").matches(serverHash))
    return provider.request(StandardIntegrityManager.StandardIntegrityTokenRequest.builder()
        .setRequestHash(serverHash).build())
}
