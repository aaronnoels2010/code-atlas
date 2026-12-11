import { useState } from "react";

export function Greeting(props: { name: string }) {
  const [n] = useState(0);
  return <p>Hello {props.name} ({n})</p>;
}
