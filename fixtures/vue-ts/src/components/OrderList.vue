<script setup lang="ts">
import { listOrders } from '@/api/orders'
import OrderRow from './OrderRow.vue'

function reload() {
  return listOrders()
}
</script>

<template>
  <ul>
    <OrderRow />
  </ul>
</template>
