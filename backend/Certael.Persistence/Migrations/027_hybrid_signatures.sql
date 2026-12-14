-- Hybrid post-quantum signatures (ECDSA + ML-DSA) are up to 4886 bytes.
-- Classical-only signatures stay valid, so existing rows keep passing.
ALTER TABLE certael_signed_configurations
    DROP CONSTRAINT IF EXISTS certael_signed_configurations_signature_check;

DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint
                 WHERE conname = 'certael_signed_configurations_signature_length') THEN
    ALTER TABLE certael_signed_configurations
      ADD CONSTRAINT certael_signed_configurations_signature_length
      CHECK (octet_length(signature) BETWEEN 64 AND 4886);
  END IF;
END
$$;
