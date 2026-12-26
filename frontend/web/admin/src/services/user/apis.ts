import { createApiFactory } from '../factory/createApiFactory';
import { Request, RequestPayloadRequired } from '../types';
import {
  GetUserProfileInput,
  UpdateUserProfileInput,
} from './input';
import {
  userMapper,
} from './mappers';
import {
  UserResponse,
} from './types';
import type { AuthUser } from '@ecommerce-platform/auth-provider';

export const apiFactory = createApiFactory('/user', { version: 'v1' });

/**
 * Get user profile for current user
 * Uses the signed-in user, because there is no user API
 *
 * @param request - Optional request parameters
 * @param request.params.userName - Optional user name (defaults to current user)
 * @param request.params.user - The signed-in user
 * @param request.params.useMock - Use mock data for development/testing
 * @returns User profile data
 *
 * @example
 * ```typescript
 * const result = await getUserProfile({
 *   params: { useMock: true }
 * });
 * ```
 */
export async function getUserProfile(
  request?: Request<GetUserProfileInput & { user?: AuthUser | null }>
) {
  const currentUser = request?.params?.user;

  if (!currentUser) {
    return null;
  }

  // Transform auth-provider user to UserResponse format
  const userResponse: UserResponse = {
    id: currentUser.sub,
    userName: currentUser.username,
    firstName: currentUser.firstName ?? currentUser.displayName,
    lastName: currentUser.lastName,
    email: currentUser.email,
    // For display only. The APIs have to check the role themselves.
    role: currentUser.roles.includes('admin') ? 'admin' : 'customer',
  };

  // Map to frontend User type
  const user = userMapper.toDto(userResponse);

  if (!user) {
    console.warn('[User API] Failed to map user response');
    return null;
  }

  return { data: user };
}

/**
 * Update user profile
 * Note: Currently not supported as there's no backend endpoint.
 * User profile updates belong to the sign-in provider.
 *
 * @param request - Request with user profile data
 * @param request.payload - User profile update data
 * @param request.params.useMock - Use mock data for development/testing
 * @returns Updated user profile
 *
 * @example
 * ```typescript
 * const result = await updateUserProfile({
 *   payload: {
 *     firstName: 'John',
 *     lastName: 'Doe'
 *   }
 * });
 * ```
 */
export async function updateUserProfile(
  request: RequestPayloadRequired<UpdateUserProfileInput>
) {
  console.warn(
    '[User API] updateUserProfile is not currently supported.',
    'Profile updates belong to the sign-in provider.'
  );

  return null;
}
