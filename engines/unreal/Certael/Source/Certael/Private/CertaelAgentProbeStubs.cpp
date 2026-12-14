// Mobile targets have no Certael Agent. These stubs satisfy the probe symbols so the
// subsystem links, and every call reports that the platform is unsupported. Games
// see IsAgentConnected() == false, exactly as on a desktop without the Agent.
#include "CoreMinimal.h"

#if !WITH_CERTAEL_AGENT
#include "certael_agent_probe.h"

extern "C" {

uint32_t certael_probe_abi_version(void) { return CERTAEL_PROBE_ABI_VERSION_1; }

certael_probe_result certael_probe_bind_nonce(const uint8_t*, size_t, uint8_t*, size_t)
{
    return CERTAEL_PROBE_UNSUPPORTED_PLATFORM;
}

certael_probe_result certael_agent_channel_open(certael_agent_channel** output)
{
    if (output != nullptr) *output = nullptr;
    return CERTAEL_PROBE_UNSUPPORTED_PLATFORM;
}

certael_probe_result certael_agent_channel_read(certael_agent_channel*, uint8_t*, uint8_t*, size_t,
    size_t* written)
{
    if (written != nullptr) *written = 0;
    return CERTAEL_PROBE_UNSUPPORTED_PLATFORM;
}

certael_probe_result certael_agent_channel_write(certael_agent_channel*, uint8_t, const uint8_t*, size_t)
{
    return CERTAEL_PROBE_UNSUPPORTED_PLATFORM;
}

void certael_agent_channel_destroy(certael_agent_channel*) {}

}
#endif
