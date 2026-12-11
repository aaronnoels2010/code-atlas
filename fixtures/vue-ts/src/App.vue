<script setup lang="ts">
import OrderList from '@/components/OrderList.vue'
import OrderDetail from './components/OrderDetail.vue'
</script>

<template>
  <div>
    <OrderList />
    <order-detail :id="1" />
    <RouterView />
    <el-button>x</el-button>
  </div>
</template>
