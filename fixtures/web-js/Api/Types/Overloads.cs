namespace A
{
    public class Foo;
}

namespace B
{
    public class Foo;
}

namespace Api.Types
{
    public class Overloads
    {
        public void Take(A.Foo foo) { }

        public void Take(B.Foo foo) { }
    }
}
