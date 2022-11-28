using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace LyRDM
{
    public sealed class Singleton<T> where T : new()
    {
        private static T instance = default(T);
        private Singleton() { }
        public static T Instance
        {
            get
            {
                if (instance == null)
                {
                    instance = new T();
                }
                return instance;
            }
            set { instance = value; }
        }
    }
}
