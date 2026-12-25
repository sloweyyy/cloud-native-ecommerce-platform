import React from 'react';
import { useNavigate } from 'react-router';
import {
  Card,
  Button,
  Empty,
  Spin,
  Typography,
  Flex,
} from 'antd';
import {
  ShoppingCartOutlined,
  RightOutlined,
} from '@ant-design/icons';
import { brandGradient } from '../../config/theme';
import { env } from '../../config';
import { formatCurrency } from '../../helpers/formatUtils';

const { Text } = Typography;

export interface CartItem {
  id: string;
  name: string;
  price: number;
  quantity: number;
  image: string;
}

interface CartPreviewProps {
  visible: boolean;
  items?: CartItem[];
  isLoading?: boolean;
  isError?: boolean;
  onRetry?: () => void;
}

/**
 * Get full image URL from relative path
 */
function getImageUrl(imagePath: string | null | undefined): string {
  if (!imagePath) {
    return '/assets/placeholder-product.png';
  }

  // If already a full URL, return as is
  if (imagePath.startsWith('http://') || imagePath.startsWith('https://')) {
    return imagePath;
  }

  // If starts with /, it's already an absolute path
  if (imagePath.startsWith('/')) {
    return `${env.apiBaseUrl}${imagePath}`;
  }

  // Otherwise, prepend the base URL
  return `${env.apiBaseUrl}/${imagePath}`;
}

/**
 * Single cart item row component
 */
function CartItemRow({
  item,
}: {
  item: CartItem;
}) {
  const itemTotal = item.price * item.quantity;

  return (
    <Flex
      gap={12}
      align="flex-start"
      style={{
        padding: '12px 0',
        borderBottom: '1px solid #f1f5f9',
      }}
    >
      {/* Product Image */}
      <div
        style={{
          width: 56,
          height: 56,
          borderRadius: 8,
          overflow: 'hidden',
          flexShrink: 0,
          background: '#f8fafc',
          border: '1px solid #e2e8f0',
        }}
      >
        <img
          src={getImageUrl(item.image)}
          alt={item.name}
          style={{
            width: '100%',
            height: '100%',
            objectFit: 'cover',
          }}
          onError={(e) => {
            const target = e.target as HTMLImageElement;
            target.src = '/assets/placeholder-product.png';
          }}
        />
      </div>

      {/* Product Info */}
      <Flex vertical flex={1} style={{ minWidth: 0 }}>
        <Text
          style={{
            fontSize: 13,
            fontWeight: 500,
            lineHeight: 1.3,
            color: '#1e293b',
            display: '-webkit-box',
            WebkitLineClamp: 2,
            WebkitBoxOrient: 'vertical',
            overflow: 'hidden',
            marginBottom: 4,
          }}
        >
          {item.name}
        </Text>

        <Flex align="center" gap={8}>
          <Text
            style={{
              fontSize: 12,
              color: '#64748b',
            }}
          >
            {formatCurrency(item.price, 'USD', 'en-US')} × {item.quantity}
          </Text>
        </Flex>
      </Flex>

      {/* Price */}
      <Flex vertical align="flex-end">
        <Text
          strong
          style={{
            fontSize: 14,
            color: brandGradient.start,
            whiteSpace: 'nowrap',
          }}
        >
          {formatCurrency(itemTotal, 'USD', 'en-US')}
        </Text>
      </Flex>
    </Flex>
  );
}

const CartPreview: React.FC<CartPreviewProps> = ({
  visible,
  items = [],
  isLoading = false,
  isError = false,
  onRetry,
}) => {
  const navigate = useNavigate();

  if (!visible) return null;

  const totalAmount = items.reduce(
    (sum, item) => sum + item.price * item.quantity,
    0
  );

  const totalQuantity = items.reduce((sum, item) => sum + item.quantity, 0);

  return (
    <Card
      style={{
        position: 'absolute',
        top: 'calc(100% + 12px)',
        right: 0,
        width: 360,
        borderRadius: 16,
        boxShadow: '0 12px 40px rgba(15, 23, 42, 0.15)',
        zIndex: 1002,
        border: 'none',
        overflow: 'hidden',
      }}
      styles={{
        header: {
          padding: '16px 20px',
          borderBottom: '1px solid #f1f5f9',
          background: '#fafbfc',
          minHeight: 'auto',
        },
        body: {
          padding: 0,
        },
      }}
      title={
        <Flex align="center" gap={8}>
          <ShoppingCartOutlined
            style={{
              fontSize: 18,
              color: brandGradient.start,
            }}
          />
          <Text strong style={{ fontSize: 15 }}>
            Cart
          </Text>
          <Text
            style={{
              fontSize: 13,
              color: '#64748b',
              fontWeight: 400,
            }}
          >
            ({totalQuantity} {totalQuantity === 1 ? 'item' : 'items'})
          </Text>
        </Flex>
      }
    >
      {isLoading ? (
        <Flex
          justify="center"
          align="center"
          style={{ padding: '48px 20px' }}
        >
          <Spin tip="Loading..." />
        </Flex>
      ) : isError && items.length === 0 ? (
        <Flex
          vertical
          align="center"
          justify="center"
          style={{ padding: '40px 20px' }}
        >
          <Text type="danger">{"We couldn't load your cart"}</Text>
          <Button
            type="link"
            onClick={() => onRetry?.()}
            style={{ marginTop: 8 }}
          >
            Try again
          </Button>
        </Flex>
      ) : items.length === 0 ? (
        <Flex
          vertical
          align="center"
          justify="center"
          style={{ padding: '40px 20px' }}
        >
          <Empty
            description={
              <Text style={{ color: '#94a3b8' }}>Your cart is empty</Text>
            }
            image={Empty.PRESENTED_IMAGE_SIMPLE}
          />
          <Button
            type="link"
            onClick={() => navigate('/store')}
            style={{ marginTop: 8 }}
          >
            Start Shopping <RightOutlined />
          </Button>
        </Flex>
      ) : (
        <>
          {/* Cart Items - scrollable */}
          <div
            style={{
              maxHeight: 280,
              overflowY: 'auto',
              padding: '8px 20px',
            }}
          >
            {items.slice(0, 5).map((item) => (
              <CartItemRow
                key={item.id}
                item={item}
              />
            ))}

            {/* Show "more items" if > 5 */}
            {items.length > 5 && (
              <Text
                style={{
                  display: 'block',
                  textAlign: 'center',
                  padding: '12px 0',
                  color: '#64748b',
                  fontSize: 13,
                }}
              >
                +{items.length - 5} more items in cart
              </Text>
            )}
          </div>

          {/* Footer - Subtotal & Actions */}
          <div
            style={{
              padding: '16px 20px',
              background: '#f8fafc',
              borderTop: '1px solid #f1f5f9',
            }}
          >
            <Flex justify="space-between" align="center" style={{ marginBottom: 16 }}>
              <Text style={{ fontSize: 14, color: '#64748b' }}>Subtotal:</Text>
              <Text
                strong
                style={{
                  fontSize: 18,
                  color: brandGradient.start,
                }}
              >
                {formatCurrency(totalAmount, 'USD', 'en-US')}
              </Text>
            </Flex>

            <Button
              type="primary"
              size="middle"
              block
              onClick={() => navigate('/checkout')}
              style={{
                height: 42,
                fontWeight: 600,
                borderRadius: 10,
              }}
            >
              Checkout
            </Button>
          </div>
        </>
      )}
    </Card>
  );
};

export default CartPreview;
