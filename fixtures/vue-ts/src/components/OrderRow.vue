<script lang="ts">
import { defineComponent } from "vue"
import { formatOrder } from "@/util/format"

export default defineComponent({
  name: "OrderRowItem",
  methods: {
    label() {
      return formatOrder({ id: 1, total: 2 })
    }
  }
})
</script>

<template>
  <li>row</li>
</template>
