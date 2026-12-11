<script setup lang="ts">
import { OrdersApi } from '@/api/orders'

const api = new OrdersApi()

function load(id: number) {
  return api.get(id)
}
</script>

<template>
  <section>detail</section>
</template>
