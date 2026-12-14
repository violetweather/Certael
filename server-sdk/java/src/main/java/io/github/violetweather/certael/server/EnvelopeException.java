package io.github.violetweather.certael.server;

/** Thrown when an envelope is malformed, non-canonical, or fails verification. */
public final class EnvelopeException extends RuntimeException {
    private static final long serialVersionUID = 1L;

    public EnvelopeException(String message) { super(message); }
}
