#!/bin/bash
# Generate ECDSA P-256 key pair
openssl ecparam -name prime256v1 -genkey -noout -out private.pem
openssl ec -in private.pem -pubout -out public.pem
echo "Generated private.pem and public.pem"
echo "Public key (SPKI base64) to be used in AppUpdateService:"
openssl ec -in public.pem -pubin -outform DER | base64
