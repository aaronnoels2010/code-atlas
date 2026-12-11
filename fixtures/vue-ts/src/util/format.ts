import type { Order } from '@/types'

export function formatOrder(o: Order): string {
  return `#${o.id}: ${o.total}`
}

export const formatTotal = (o: Order): string => String(o.total)
