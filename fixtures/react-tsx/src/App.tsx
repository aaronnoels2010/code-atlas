import { Greeting } from "./components/Greeting";
import { UserBadge } from "./components/UserBadge";

export default function App() {
  return (
    <main>
      <Greeting name="Ada" />
      <UserBadge userId={7} />
    </main>
  );
}
