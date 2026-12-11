import axios from "axios"
// fetch("/api/ignored-in-comment");
const note = 'fetch("/api/ignored-in-string")'

export interface IOrdersApi {
  list(): Promise<Response>
  get(id: number): Promise<Response>
}

export class OrdersApi implements IOrdersApi {
  async list() {
    return fetch("/api/orders")
  }
  async get(id: number) {
    return fetch(`/api/orders/${id}`)
  }
  async create() {
    return fetch("/api/orders", { method: "POST" })
  }
  async remove(id: number) {
    return axios.delete("/api/orders/" + id)
  }
  static async base(url: string) {
    await fetch("/api/missing")
    await fetch("/api/orders/new")
    await fetch(url)
  }
}

export async function listOrders() {
  return new OrdersApi().list()
}
