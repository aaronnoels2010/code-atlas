import { Route, Routes } from "react-router";
import { Home } from "./pages/Home";
import { Layout } from "./components/Layout";

export default function App() {
  return (
    <Routes>
      <Route path="/" element={<Home />} />
      <Route path="/app" element={<Layout />} />
    </Routes>
  );
}
