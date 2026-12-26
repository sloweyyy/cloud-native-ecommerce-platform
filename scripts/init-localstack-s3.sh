#!/bin/bash

# Creates the image bucket in LocalStack and uploads the product images.
# Docker Compose runs it inside the LocalStack container at every start.
# By hand: scripts/init-localstack-s3.sh [bucket] [endpoint] [images directory]
# It can run again: it deletes nothing.

set -euo pipefail

BUCKET_NAME="${1:-ecommerce-product-images}"
LOCALSTACK_ENDPOINT="${2:-http://localhost:4566}"
IMAGES_DIR="${3:-${IMAGES_DIR:-./assets/product-images}}"

export AWS_ACCESS_KEY_ID=test
export AWS_SECRET_ACCESS_KEY=test
export AWS_DEFAULT_REGION=us-east-1

s3() { aws --endpoint-url="$LOCALSTACK_ENDPOINT" "$@"; }

echo "Waiting for LocalStack at $LOCALSTACK_ENDPOINT..."
for i in {1..30}; do
    if curl -s "$LOCALSTACK_ENDPOINT/_localstack/health" | grep -q '"s3"'; then
        break
    fi
    if [ "$i" -eq 30 ]; then
        echo "ERROR: LocalStack did not start within 60 seconds" >&2
        exit 1
    fi
    sleep 2
done

if s3 s3api head-bucket --bucket "$BUCKET_NAME" > /dev/null 2>&1; then
    echo "Bucket $BUCKET_NAME exists"
else
    s3 s3 mb "s3://$BUCKET_NAME"
fi

# The browser reads the images without a key.
s3 s3api put-bucket-policy --bucket "$BUCKET_NAME" --policy '{
    "Version": "2012-10-17",
    "Statement": [{
        "Sid": "PublicReadGetObject",
        "Effect": "Allow",
        "Principal": "*",
        "Action": "s3:GetObject",
        "Resource": "arn:aws:s3:::'"$BUCKET_NAME"'/*"
    }]
}'

if [ ! -d "$IMAGES_DIR" ]; then
    echo "WARNING: $IMAGES_DIR not found. The bucket has no product images." >&2
    exit 0
fi

for type in png:image/png jpg:image/jpeg jpeg:image/jpeg webp:image/webp; do
    s3 s3 cp "$IMAGES_DIR" "s3://$BUCKET_NAME/products/" --recursive --only-show-errors \
        --exclude "*" --include "*.${type%%:*}" --content-type "${type#*:}"
done

echo "Images in the bucket: $(s3 s3 ls "s3://$BUCKET_NAME/products/" | wc -l | tr -d ' ')"
