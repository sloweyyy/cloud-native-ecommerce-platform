import { useState, useCallback, useMemo, useEffect, useRef } from 'react';

import {
  Alert,
  Button,
  Col,
  Form,
  Row,
  Space,
  Spin,
  Typography,
  message,
} from 'antd';
import {
  ShoppingCartOutlined,
  ArrowLeftOutlined,
} from '@ant-design/icons';
import { useNavigate } from '@tanstack/react-router';

import { AppInjectorProps } from '@ecommerce-platform/app-injector';
import { useAuth } from '@ecommerce-platform/auth-provider';
import {
  useGetBasket,
  useCheckout,
  useUpdateBasketItem,
  useRemoveBasketItem,
  useIsBasketChanging,
  CART_UPDATED_EVENT,
} from '../services/basket/hooks';
import OrderSummaryCard from '../components/OrderSummaryCard';
import DeliveryForm, {
  fromSignIn,
  splitApiErrors,
  trimDetails,
} from '../components/DeliveryForm';
import type { DeliveryDetails } from '../components/DeliveryForm';
import PaymentMethodCard from '../components/PaymentMethodCard';
import OrderTotalCard from '../components/OrderTotalCard';
import { getCartProblem, getCheckoutProblem } from '../helpers/checkoutProblem';
import type { CheckoutProblem } from '../helpers/checkoutProblem';
import { handleNavigateToStore } from '../helpers/checkoutHelpers';
import type { ApiError } from '../http/http-client.types';
import { isSameProduct } from '../services/basket/apis';
import type { BasketItem } from '../services/basket/schemas';

const { Title, Text, Paragraph } = Typography;

const DELIVERY_FORM_ID = 'delivery';

type CheckoutProps = {
  config?: AppInjectorProps['config'];
};

export default function Checkout(props: CheckoutProps) {
  const { config } = props;

  const [paymentMethod, setPaymentMethod] = useState<number>(0);
  const [form] = Form.useForm<DeliveryDetails>();
  const [problem, setProblem] = useState<CheckoutProblem | null>(null);
  const [isPlacingOrder, setIsPlacingOrder] = useState(false);
  // The state changes only with the next render, too late for a double click.
  const isPlacingOrderRef = useRef(false);
  const [invalidField, setInvalidField] = useState<
    keyof DeliveryDetails | null
  >(null);
  const [unsentRows, setUnsentRows] = useState<string[]>([]);

  const navigate = useNavigate();
  const { user } = useAuth();
  const {
    data: basketResponse,
    isLoading,
    isError,
    isFetching,
    refetch: refetchBasket,
  } = useGetBasket();
  const basket = basketResponse?.data ?? null;

  const { mutateAsync: checkout } = useCheckout();
  const { mutateAsync: updateItem } = useUpdateBasketItem();
  const { mutateAsync: removeItems } = useRemoveBasketItem();
  const isBasketChanging = useIsBasketChanging();

  const reloadBasket = useCallback(
    async (next: CheckoutProblem) => {
      const { isError: reloadFailed } = await refetchBasket();
      // The cart in the header of the host can be old, too.
      window.dispatchEvent(new CustomEvent(CART_UPDATED_EVENT));
      setProblem({ ...next, needsReload: reloadFailed });
    },
    [refetchBasket]
  );

  const showProblem = useCallback(
    async (next: CheckoutProblem) => {
      if (next.needsReload) {
        await reloadBasket(next);
      } else {
        setProblem(next);
      }
    },
    [reloadBasket]
  );

  const changeCart = useCallback(
    async (change: () => Promise<unknown>) => {
      try {
        await change();
        setProblem((current) => (current?.needsReload ? current : null));
      } catch (error) {
        await showProblem(getCartProblem(error as ApiError));
      }
    },
    [showProblem]
  );

  const handleUpdateQuantity = useCallback(
    ({ productId }: BasketItem, quantity: number) =>
      changeCart(() => updateItem({ productId, quantity })),
    [changeCart, updateItem]
  );

  const handleRemoveItem = useCallback(
    (productId: string) => {
      changeCart(() => removeItems({ productIds: [productId] }));
    },
    [changeCart, removeItems]
  );

  const handleUnsentChange = useCallback(
    (productId: string, isUnsent: boolean) => {
      setUnsentRows((rows) => {
        if (rows.includes(productId) === isUnsent) {
          return rows;
        }
        return isUnsent
          ? [...rows, productId]
          : rows.filter((row) => row !== productId);
      });
    },
    []
  );

  useEffect(() => {
    refetchBasket();
  }, [refetchBasket]);

  const isEmpty = !basket?.items?.length;
  useEffect(() => {
    // New products after an order make a new order possible.
    if (!isEmpty) {
      isPlacingOrderRef.current = false;
    }
  }, [isEmpty]);

  // The fields are disabled during the request and cannot get the focus then.
  useEffect(() => {
    if (!isPlacingOrder && invalidField) {
      form.scrollToField(invalidField, { focus: true, block: 'center' });
      setInvalidField(null);
    }
  }, [isPlacingOrder, invalidField, form]);

  const subtotal = useMemo(
    () =>
      basket?.items?.reduce(
        (sum: number, item: BasketItem) => sum + item.price * item.quantity,
        0
      ) ?? 0,
    [basket?.items]
  );

  const originalTotal = useMemo(
    () =>
      basket?.items?.reduce(
        (sum: number, item: BasketItem) => sum + item.originalPrice * item.quantity,
        0
      ) ?? 0,
    [basket?.items]
  );

  const totalSavings = useMemo(
    () =>
      basket?.items?.reduce(
        (sum: number, item: BasketItem) => sum + item.discountAmount * item.quantity,
        0
      ) ?? 0,
    [basket?.items]
  );

  const shipping = 0;
  const tax = 0;
  const total = useMemo(() => subtotal + shipping + tax, [subtotal]);

  // An order has to match the quantities and prices on the screen.
  const canPlaceOrder =
    unsentRows.length === 0 && !isBasketChanging && !problem?.needsReload;

  const unavailableItems = (basket?.items ?? []).filter((item) =>
    problem?.unavailableIds?.some((id) => isSameProduct(id, item.productId))
  );

  function renderNotice() {
    if (!problem) {
      return null;
    }
    let { title, description } = problem;
    let action = null;
    if (problem.needsReload) {
      description = "We couldn't load your cart again, so the total can be old.";
      action = (
        <Button
          size="small"
          loading={isFetching}
          onClick={() => reloadBasket(problem)}
        >
          Try again
        </Button>
      );
    } else if (unavailableItems.length > 0) {
      const names = unavailableItems.map((item) => item.productName);
      title = `${title}: ${names.join(', ')}`;
      action = (
        <Button
          size="small"
          loading={isBasketChanging}
          onClick={() =>
            changeCart(() =>
              removeItems({
                productIds: unavailableItems.map((item) => item.productId),
              })
            )
          }
        >
          Remove from cart
        </Button>
      );
    } else if (problem.unavailableIds) {
      // Removed in the meantime, for example in another tab.
      return null;
    } else if (problem.showTotal) {
      description = `${description} The total is now $${total.toFixed(2)}.`;
    }
    return (
      <Alert
        type={problem.type}
        showIcon
        message={title}
        description={
          <Space direction="vertical">
            {description}
            {action}
          </Space>
        }
      />
    );
  }
  const notice = renderNotice();

  async function handleCheckoutError(error: ApiError) {
    const next = getCheckoutProblem(error);
    if (error.statusCode === 400) {
      const { fields, others } = splitApiErrors(error.errors);
      if (fields.length > 0) {
        form.setFields(fields);
        setInvalidField(fields[0].name);
      }
      if (others.length > 0) {
        next.description = others.join(' ');
      }
      if (fields.length > 0 && others.length === 0) {
        return;
      }
    }
    await showProblem(next);
  }

  async function handlePlaceOrder(details: DeliveryDetails) {
    // Enter in a field also gets here, so the disabled button is not enough.
    if (isPlacingOrderRef.current || !canPlaceOrder) {
      return;
    }
    isPlacingOrderRef.current = true;
    setIsPlacingOrder(true);
    setProblem(null);
    try {
      await checkout({
        ...trimDetails(details),
        paymentMethod,
        seenItems: basket?.items ?? [],
      });
      message.success('Order placed successfully!');
      navigate({ to: '/' });
      // The lock stays: a click from a moment ago must not order again.
    } catch (error) {
      await handleCheckoutError(error as ApiError);
      isPlacingOrderRef.current = false;
    }
    setIsPlacingOrder(false);
  }

  function handleBackToShopping() {
    handleNavigateToStore(config);
  }

  if (isLoading) {
    return (
      <Space
        direction="vertical"
        align="center"
        style={{ width: '100%', padding: '100px 0' }}
      >
        <Spin size="large" />
      </Space>
    );
  }

  if (isError && !basket) {
    return (
      <Alert
        type="error"
        showIcon
        message="We couldn't load your cart"
        description="Please try again in a moment."
        action={
          <Button
            size="small"
            loading={isFetching}
            onClick={() => refetchBasket()}
          >
            Try again
          </Button>
        }
      />
    );
  }

  if (!basket || isEmpty) {
    return (
      <Space
        direction="vertical"
        align="center"
        size="large"
        style={{ width: '100%', padding: '100px 20px' }}
      >
        {notice}
        <ShoppingCartOutlined style={{ fontSize: 64 }} />
        <Title level={3}>Your cart is empty</Title>
        <Paragraph>Add some products to continue with checkout.</Paragraph>
        <Button type="primary" onClick={handleBackToShopping}>
          Back to Shopping
        </Button>
      </Space>
    );
  }

  return (
    <Space
      direction='vertical'
      size="large"
      style={{
        margin: '0 auto',
        padding: '24px 16px',
        width: '100%',
      }}
      align='center'
    >
      {/* Header */}
      <Space direction="vertical" size="small" style={{ width: '100%', maxWidth: 1200 }}>
        <Button
          type="link"
          icon={<ArrowLeftOutlined />}
          onClick={handleBackToShopping}
          style={{ padding: 0 }}
        >
          Back to Shopping
        </Button>
        <Title level={2}>Checkout</Title>
        <Text type="secondary">Complete your purchase securely</Text>
        <Row gutter={[24, 24]}>
          {/* Left Column - Order Items & Forms */}
          <Col xs={24} lg={16}>
            <OrderSummaryCard
              items={basket.items}
              onUpdateQuantity={handleUpdateQuantity}
              onRemove={handleRemoveItem}
              onUnsentChange={handleUnsentChange}
              disabled={isPlacingOrder}
            />

            <DeliveryForm
              id={DELIVERY_FORM_ID}
              form={form}
              initialValues={fromSignIn(user)}
              disabled={isPlacingOrder}
              onSubmit={handlePlaceOrder}
            />

            <PaymentMethodCard
              paymentMethod={paymentMethod}
              onPaymentMethodChange={setPaymentMethod}
            />
          </Col>

          {/* Right Column - Order Total */}
          <Col xs={24} lg={8}>
            <OrderTotalCard
              originalTotal={originalTotal}
              subtotal={subtotal}
              shipping={shipping}
              tax={tax}
              total={total}
              totalSavings={totalSavings}
              isCheckingOut={isPlacingOrder}
              formId={DELIVERY_FORM_ID}
              disabled={!canPlaceOrder}
              notice={notice}
            />
          </Col>
        </Row>
      </Space>
    </Space>
  );
}
